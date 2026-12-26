// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Hud;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
// autoaim-self: a run that derails into an exception (a mutation control usually) ends as a clean TEST FAIL, exit 1, not a crash code.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL; then an unhandled exception: {(e.ExceptionObject as Exception)?.GetType().Name}");
    Console.WriteLine("TEST FAIL");
    Environment.Exit(1);
};
var system = new AutoAimSystem(); system.Load();
// g46: the product default is ON. The checks before R21-G's fresh character run an explicit OFF
// (every port turned off), which is the normal mode those rows describe.
Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
var ports = (AutoAimTargeting[])typeof(AutoAimSystem).GetField("Ports", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
AutoAimTargeting Port(int slot) => ports[HudSystem.PortOf(slot)];
// R21 review L1: a deterministic host clock, one 60 Hz update (16 ms) per Tick; a pause is the clock moving without a Tick.
long clock = 0;
AutoAimSystem.Clock = () => clock;
// ANS R3: a game tick is UpdateUI (it runs paused or not) then, on the ticks the players update, Prepare. A pause is ticks of UpdateUI alone;
// a frame hitch is only the clock moving (every tick still runs, late).
void Tick() { clock += 16; system.UpdateUI(null); AutoAimSystem.Prepare(EngineDriver.Session); }
void Paused(long ms, int ticks = 1) { clock += ms; for (int i = 0; i < ticks; i++) system.UpdateUI(null); }
void Hitch(long ms) => clock += ms;
void Clear() { foreach (ref var pad in MeleeGamepads.Pads.AsSpan()) pad.Buttons = 0; Main.keyState = new(); }
void All(GamepadButtons button) { for (int slot = 0; slot < 4; slot++) MeleeGamepads.Pads[slot].Buttons = button; }
// R21: Down acts on its RELEASE (a tap shorter than one second); one second held toggles Auto Aim Assist Mode instead. Every
// Down of the R25/U11/U20 checks below is therefore pressed and released before its check (they were press-only before R21).
void TapDown() { All(GamepadButtons.DPadDown); Tick(); Clear(); Tick(); }
EngineSession Setup()
{
    system.OnWorldUnload(); Clear(); Main.hasFocus = MeleeGamepads.LastPollFocused = true;
    Main.drawingPlayerChat = Main.editSign = Main.editChest = Main.blockInput = false;
    MeleeTerraria.Common.Debug.LabSystem.AcceptsRealInput = true;
    MeleeTerraria.Common.Debug.LabScript.Driving = MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked = MeleeCursorSystem.Active = false;
    MeleeControls.ControllersDirect = true; MeleeControls.LastControllerIndex = 0;
    int[] map = { 2, 0, 3, 1 }; Array.Copy(map, HudSystem.Map, 4);
    for (int slot = 0; slot < 4; slot++) { LocalPads.Controllers[slot] = slot; MeleeGamepads.Pads[slot].Connected = true; }
    Collision.Blocked.Clear();
    for (int i = 0; i < 200; i++) Main.npc[i] = new NPC { whoAmI = i };
    for (int i = 0; i < 4; i++) Main.npc[i] = new NPC { whoAmI = i, active = true, type = 1, position = new(1100 + i * 100, 800) };
    var s = EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = 8 } };
    for (int slot = 1; slot < 4; slot++) s.OtherStates[slot] = s.State;
    Tick(); All(GamepadButtons.DPadDown); Tick(); Clear(); Tick(); return s;
}
var gates = new (string Name, Action<bool> Set)[]
{
    ("focus", off => Main.hasFocus = !off),
    ("lab input", off => MeleeTerraria.Common.Debug.LabSystem.AcceptsRealInput = !off),
    ("script", off => MeleeTerraria.Common.Debug.LabScript.Driving = off),
    ("CSS", off => MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked = off),
    ("cursor", off => MeleeCursorSystem.Active = off)
};
foreach (var gate in gates)
{
    Setup(); All(GamepadButtons.DPadRight); Tick(); gate.Set(true); Tick();
    // The gated source can supply a neutral sample without a physical release.
    All(0); Tick(); All(GamepadButtons.DPadRight); gate.Set(false); Tick(); Tick();
    for (int slot = 0; slot < 4; slot++) Check(Port(slot).Target == 1, gate.Name + " holds port " + slot);
    Clear(); Tick(); All(GamepadButtons.DPadRight); Tick();
    for (int slot = 0; slot < 4; slot++) Check(Port(slot).Target == 2, gate.Name + " release re-arms port " + slot);
}
foreach (string loss in new[] { "death", "despawn", "recycle" })
{
    Setup(); All(GamepadButtons.DPadRight); Tick(); Main.hasFocus = false; Tick();
    if (loss == "death") Main.npc[1].life = 0;
    if (loss == "despawn") Main.npc[1].active = false;
    if (loss == "recycle") Main.npc[1].GetGlobalNPC<AutoAimNpcIdentity>().OnSpawn(Main.npc[1], null);
    // Succession processes world facts even while input is gated; it is not input reactivation.
    Tick(); Main.hasFocus = true; Tick(); Tick();
    for (int slot = 0; slot < 4; slot++) Check(Port(slot).Target == 0 && NativeAutoAim.Targets[slot].Enabled, loss + " succession while input gated " + slot);
    Main.npc[1].active = true; Main.npc[1].life = 100; Tick();
    for (int slot = 0; slot < 4; slot++) Check(Port(slot).Target == 0, loss + " held arrival keeps succession lock " + slot);
    Clear(); Tick(); All(GamepadButtons.DPadLeft); Tick();
    for (int slot = 0; slot < 4; slot++) Check(Port(slot).Target == 3, loss + " fresh press cycles from the succession lock " + slot);
}
var modals = new (string Name, Action<bool> Set)[]
{
    ("chat", off => Main.drawingPlayerChat = off), ("sign", off => Main.editSign = off),
    ("chest", off => Main.editChest = off), ("block input", off => Main.blockInput = off)
};
foreach (var modal in modals)
foreach (bool keyboard in new[] { false, true })
{
    Setup();
    if (keyboard) Main.keyState = new(Keys.P); else MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadRight;
    Tick(); modal.Set(true); Tick(); modal.Set(false); Tick(); Tick();
    Check(Port(0).Target == 1, modal.Name + " held restore " + keyboard);
    Check(Enumerable.Range(1, 3).All(slot => Port(slot).Target == 0), modal.Name + " P1-only " + keyboard);
    Clear(); Tick(); if (keyboard) Main.keyState = new(Keys.P); else MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadRight;
    Tick(); Check(Port(0).Target == 2, modal.Name + " valid release re-arms " + keyboard);
}
Setup(); All(GamepadButtons.DPadRight); Tick(); Main.hasFocus = false; MeleeGamepads.LastPollFocused = false; All(0); Tick();
Main.hasFocus = true; Tick(); Check(ports.All(p => p.Target == 1), "cached neutral after restored focus is not physical release");
MeleeGamepads.LastPollFocused = true; All(GamepadButtons.DPadRight); Tick();
Check(ports.All(p => p.Target == 1), "first focused held poll cannot cycle");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(ports.All(p => p.Target == 2), "focused physical release re-arms");
Setup(); TapDown(); Check(ports.All(p => !p.Enabled), "toggle OFF four ports");
// R21: a Down held across a focus loss is cancelled, so its release after the focus returns is no tap.
All(GamepadButtons.DPadDown); Tick(); Main.hasFocus = false; Tick(); Main.hasFocus = true; Tick(); Clear(); Tick();
Check(ports.All(p => !p.Enabled), "held toggle restore does not re-enable");
TapDown(); Check(ports.All(p => p.Enabled), "toggle release re-arms");
var session = Setup(); All(GamepadButtons.DPadDown); Tick(); session.Spawns++; Tick(); Tick();
Check(ports.All(p => !p.Enabled && p.Target == -1), "session spawn reset cannot enable held toggle");
Clear(); Tick(); Check(ports.All(p => !p.Enabled), "R21 the release of a Down held across a session reset is no tap");
TapDown(); Check(ports.All(p => p.Enabled), "session reset release re-arms");
Setup(); All(GamepadButtons.DPadRight); Tick();
EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = 8 } };
for (int slot = 1; slot < 4; slot++) EngineDriver.Session.OtherStates[slot] = EngineDriver.Session.State;
All(GamepadButtons.DPadDown); Tick(); Check(ports.All(p => !p.Enabled), "new session consumes input arriving across transition");
Clear(); Tick(); TapDown(); Check(ports.All(p => p.Enabled), "new session fresh toggle");
Setup(); All(GamepadButtons.DPadRight); Tick(); LocalPads.Controllers[2] = 3; Tick();
Check(Port(2).Target == 1 && Port(0).Target == 1, "controller reassignment consumes held sample independently");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(Port(2).Target == 2, "new controller release re-arms");
Setup(); All(GamepadButtons.DPadRight); Tick(); MeleeGamepads.Pads[2].Connected = false; Tick(); MeleeGamepads.Pads[2].Connected = true; Tick();
Check(Port(2).Target == 1, "disconnected neutral cannot re-arm");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(Port(2).Target == 2, "reconnected physical release re-arms");
Setup(); All(GamepadButtons.DPadRight); Tick(); (HudSystem.Map[0], HudSystem.Map[1]) = (HudSystem.Map[1], HudSystem.Map[0]); Tick();
Check(Port(0).Target == 1 && Port(1).Target == 1, "slot/port remap consumes held source");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(Port(0).Target == 2 && Port(1).Target == 2, "remapped release re-arms");
Setup(); MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadRight; Tick();
MeleeControls.ControllersDirect = false; Main.keyState = new(Keys.P); Tick(); Check(Port(0).Target == 1, "input mode switch consumes new source held key");
Clear(); Tick(); Main.keyState = new(Keys.P); Tick(); Check(Port(0).Target == 2, "keyboard mode release re-arms");
Setup(); MeleeGamepads.Pads[0].Buttons = GamepadButtons.DPadRight; Tick(); Main.drawingPlayerChat = true;
MeleeGamepads.Pads[1].Buttons = GamepadButtons.DPadRight; Tick();
Check(Port(0).Target == 1 && Port(1).Target == 1, "P1 modal does not gate another player");
// R25 through production Prepare/Draw: Down releases only a ring Draw paints; otherwise one Down selects.
var layers = new List<Terraria.UI.GameInterfaceLayer>(); system.ModifyInterfaceLayers(layers);
// Markers Draw paints: a U20 lock-on is 6 LockOn_Cursor sprites (3 arrows x fill/outline); the pre-U20 ring was 64 line sprites.
// U20b fade-out: a released marker fades for up to 9 drawn frames (vanilla's -0.1 per frame), so this counts the 12th frame,
// the settled picture: the rings of the current locks. The fade itself is checked by U20b-K.
int Rings()
{
    for (int frame = 0; frame < 12; frame++) { Main.spriteBatch.Lines.Clear(); ((Terraria.UI.LegacyGameInterfaceLayer)layers[0]).Draw(); }
    var lockOn = Terraria.GameContent.TextureAssets.LockOnCursor.Value;
    return Main.spriteBatch.Lines.Count(l => l.Texture == lockOn) / 6 + Main.spriteBatch.Lines.Count(l => l.Texture != lockOn) / 64;
}
Setup(); Main.npc[1].position = new(2300, 800); Main.npc[2].active = Main.npc[3].active = false; Tick();
Main.npc[0].life = 0; Tick();
// U11 supersedes R25 here: succession never marks an off-screen NPC; with none on screen the auto-mark is cancelled.
Check(ports.All(p => !p.Enabled && p.Target == -1) && Rings() == 0 && NativeAutoAim.Targets.All(t => !t.Enabled),
    "U11 (was R25) death with only an off-screen NPC cancels the auto-mark");
Main.npc[2].active = true; Main.npc[2].position = new(1250, 800); Tick();
Check(ports.All(p => !p.Enabled), "U11 (was R25) a newcomer on screen does not re-arm OFF aim");
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 2) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "R25 death: ONE Down marks the on-screen enemy, four ports");
TapDown();
Check(ports.All(p => !p.Enabled) && Rings() == 0, "R25 visible ring: one Down releases");
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 2) && Rings() == 4, "R25 visible ring: next Down re-marks");
Setup(); MeleeGamepads.Pads[1].Buttons = GamepadButtons.DPadRight; Tick(); Clear(); Tick();
Check(Port(1).Target == 1 && Port(0).Target == 0 && Port(2).Target == 0 && Port(3).Target == 0, "R25 setup: P-of-slot1 on NPC1, others on NPC0");
Main.npc[0].position = new(2400, 800); Tick();
Check(Port(0).Target == 0 && Rings() == 1, "R25 lock leaving the screen is retained without its ring");
TapDown();
Check(Port(0).Enabled && Port(0).Target == 1 && Port(2).Target == 1 && Port(3).Target == 1 && !Port(1).Enabled,
    "R25 per port in one tick: off-screen locks select anew, the visible ring releases");
TapDown();
Check(!Port(0).Enabled && !Port(2).Enabled && !Port(3).Enabled && Port(1).Enabled && Port(1).Target == 1, "R25 per port second Down toggles each back");
Setup(); Main.npc[0].dontTakeDamage = true; Tick();
Check(ports.All(p => p.Target == 0) && Rings() == 0, "R25 invulnerable-but-alive lock retained without ring");
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 1), "R25 invalid lock: ONE Down marks a valid enemy");
// R21: the tap is released on the first frame after the death (a stale release would switch aim OFF).
Setup(); All(GamepadButtons.DPadDown); Tick(); Main.npc[0].life = 0; Clear(); Tick();
Check(ports.All(p => p.Enabled && p.Target == 1), "R25 Down on the first frame after death selects, no stale release");
Setup(); for (int i = 1; i < 4; i++) Main.npc[i].active = false; Main.npc[0].position = new(2400, 800); Tick();
TapDown();
// U11 supersedes R25 here: with nothing on screen to mark, Down keeps the off-screen lock remembered (no ring, no aim).
Check(ports.All(p => p.Enabled && p.Target == 0) && Rings() == 0 && NativeAutoAim.Targets.All(t => !t.Enabled),
    "U11 (was R25) only an off-screen candidate: Down keeps it remembered, no ring, no aim");
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 0) && Rings() == 0, "U11 (was R25) a second Down with nothing visible still marks nothing");
Main.npc[0].position = new(1100, 800); Tick();
Check(ports.All(p => p.Enabled && p.Target == 0) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled),
    "U11 the remembered enemy back on screen restores ring and aim");

// U11 through production Prepare/Draw/native: only on-screen enemies are marked; an off-screen lock is remembered, never aimed at.
// Screen is x in [-40, 1960], y in [-40, 1120] (1920x1080, identity view). Fighters' centre (1000, 979), feet y 1000.
// NPC at x 2100 is off screen, frontal, in range and with clear LOS; at y 1050 it is on screen but below the feet.
Setup(); Check(Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "U11 control: a visible lock keeps ring and aim");
// Rule 1: acquisition, succession and cycling only see the screen.
All(GamepadButtons.DPadDown); Tick(); Clear(); Tick();
Main.npc[0].position = new(2100, 800); Main.npc[1].position = new(1200, 1050); Main.npc[2].active = Main.npc[3].active = false; Tick();
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 1) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled),
    "U11-1 Down marks the visible enemy, not a better-ranked (above-feet) off-screen one");
Main.npc[1].life = 0; Tick();
Check(ports.All(p => !p.Enabled) && Rings() == 0 && NativeAutoAim.Targets.All(t => !t.Enabled), "U11-1 death with only an off-screen enemy cancels the auto-mark");
Setup(); Main.npc[1].position = new(2100, 800); Main.npc[2].position = new(1300, 1050); Main.npc[3].active = false; Tick();
Main.npc[0].life = 0; Tick();
Check(ports.All(p => p.Enabled && p.Target == 2) && Rings() == 4, "U11-1 death succeeds to the visible enemy, not a better-ranked off-screen one");
Setup(); Main.npc[1].position = new(2100, 800); Tick();
All(GamepadButtons.DPadRight); Tick(); Check(ports.All(p => p.Target == 2), "U11-1 Right cycles to the next visible enemy");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(ports.All(p => p.Target == 3), "U11-1 Right continues in the visible pool");
Clear(); Tick(); All(GamepadButtons.DPadRight); Tick(); Check(ports.All(p => p.Target == 0) && Rings() == 4, "U11-1 Right wraps past an off-screen enemy");
Clear(); Tick(); All(GamepadButtons.DPadLeft); Tick(); Check(ports.All(p => p.Target == 3) && Rings() == 4, "U11-1 Left wraps past an off-screen enemy");
// Obstacle probes measure the same on-screen pool Select ranks: an off-screen boss must not skip the visible group's probes.
Setup(); All(GamepadButtons.DPadDown); Tick(); Clear(); Tick();
Collision.Blocked.Add(1100); Main.npc[2].position = new(2100, 800); Main.npc[2].boss = true; Main.npc[3].active = false; Tick();
Main.GameUpdateCount++; // a new host frame: the per-frame probe cache from Setup's own Down (LOS still clear) must not be reused
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 1) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled),
    "U11-1 an off-screen boss neither wins nor skips the visible group's obstacle ranking (clear farther beats blocked nearer)");
// Rule 2: remembered, not aimed at, restored by identity; also when the camera (not the enemy) moves.
Setup(); Main.npc[0].position = new(2100, 800); Tick();
Check(ports.All(p => p.Enabled && p.Target == 0) && Rings() == 0, "U11-2 a lock leaving the screen is remembered without its ring");
Check(NativeAutoAim.Targets.All(t => !t.Enabled), "U11-2 the remembered off-screen lock is never aimed at (frontal, clear LOS, in range)");
Tick(); Check(ports.All(p => p.Target == 0), "U11-2 visible enemies do not replace the remembered lock by themselves");
Main.npc[0].position = new(1100, 800); Tick();
Check(ports.All(p => p.Enabled && p.Target == 0) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "U11-2 the same enemy back on screen restores ring and aim");
Setup(); Main.screenPosition = new(1200, 0); Tick();
Check(ports.All(p => p.Target == 0) && Rings() == 0 && NativeAutoAim.Targets.All(t => !t.Enabled), "U11-2 the camera moving away also makes the lock remembered");
Main.screenPosition = new(0, 0); Tick();
Check(ports.All(p => p.Target == 0) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "U11-2 the camera coming back restores ring and aim");
Setup(); for (int i = 1; i < 4; i++) Main.npc[i].active = false; Main.npc[0].position = new(2100, 800); Tick();
Main.npc[0].GetGlobalNPC<AutoAimNpcIdentity>().OnSpawn(Main.npc[0], null); Tick();
Check(ports.All(p => !p.Enabled && p.Target == -1), "U11-2 a recycled slot ends the remembered identity (nothing visible: OFF)");
Main.npc[0].position = new(1100, 800); Tick();
Check(ports.All(p => !p.Enabled) && Rings() == 0, "U11-2 the recycled NPC coming on screen is never restored as the old lock");
Setup(); MeleeGamepads.Pads[1].Buttons = GamepadButtons.DPadRight; Tick(); Clear(); Tick();
Main.npc[0].position = new(2100, 800); Tick();
Check(!NativeAutoAim.Targets[0].Enabled && NativeAutoAim.Targets[1].Enabled && !NativeAutoAim.Targets[2].Enabled && !NativeAutoAim.Targets[3].Enabled
    && Rings() == 1, "U11-2 per port: only the remembered locks stop aiming; the visible lock keeps aiming");
Main.npc[0].position = new(1100, 800); Tick();
Check(NativeAutoAim.Targets.All(t => t.Enabled) && Rings() == 4 && Port(0).Target == 0 && Port(1).Target == 1, "U11-2 per port: each remembered lock is restored to its own port");
// Rule 3: one press with a remembered lock marks a visible enemy and forgets the old one.
Setup(); Main.npc[0].position = new(2100, 800); Main.npc[1].position = new(1200, 1050); Main.npc[2].active = Main.npc[3].active = false; Tick();
Check(ports.All(p => p.Target == 0) && Rings() == 0, "U11-3 setup: remembered off-screen lock that outranks the visible enemy");
TapDown();
Check(ports.All(p => p.Enabled && p.Target == 1) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "U11-3 ONE Down marks the visible enemy");
Main.npc[0].position = new(1100, 800); Tick();
Check(ports.All(p => p.Target == 1), "U11-3 the replaced lock is forgotten: its return does not take the ring back");
Setup(); Main.npc[0].position = new(2100, 800); Tick(); All(GamepadButtons.DPadLeft); Tick();
Check(ports.All(p => p.Target == 3) && Rings() == 4, "U11-3 Left from a remembered lock marks the nearest visible enemy on that side");
// Rule 4: forgotten on death and on explicit OFF.
Setup(); Main.npc[0].position = new(2100, 800); Tick(); Main.npc[0].life = 0; Tick();
Check(ports.All(p => p.Enabled && p.Target == 1) && Rings() == 4, "U11-4 the remembered lock dying succeeds to the best visible enemy");
Setup(); TapDown(); Main.npc[0].position = new(2100, 800); Tick(); Main.npc[0].position = new(1100, 800); Tick();
Check(ports.All(p => !p.Enabled) && Rings() == 0, "U11-4 explicit OFF forgets: the enemy returning is not re-marked");

// U20 through production Prepare/Draw: Terraria's own lock-on per port (P1 red, P2 blue, P3 vanilla yellow, P4 green), stacked
// outward by ARRIVAL order on a shared enemy, same arrow size, no overlap. Who is marked is never changed by drawing.
var lockOnTexture = Terraria.GameContent.TextureAssets.LockOnCursor.Value;
int[] slotOfPort = new int[4];
Color[] tintOf = { new(250, 60, 55), new(25, 75, 240), Main.OurFavoriteColor, new(55, 230, 70) };
string[] nameOf = { "P1", "P2", "P3", "P4" };
const float Step = 32f; // production RingStep (U20b: outer ring of two)
List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> Frame()
{
    Main.spriteBatch.Lines.Clear(); ((Terraria.UI.LegacyGameInterfaceLayer)layers[0]).Draw(); return Main.spriteBatch.Lines.ToList();
}
// All four ports OFF with Setup's four visible 16x16 NPCs, and the drawing state has seen them OFF.
void Fresh()
{
    Main.GameViewMatrix.Zoom = new(1, 1); Main.screenPosition = new(0, 0); Main.GlobalTimeWrappedHourly = 0.25f;
    Setup(); All(GamepadButtons.DPadDown); Tick(); Clear(); Tick(); Frame();
    for (int slot = 0; slot < 4; slot++) slotOfPort[HudSystem.PortOf(slot)] = slot;
}
void Press(int port, GamepadButtons button) { Clear(); MeleeGamepads.Pads[slotOfPort[port]].Buttons = button; Tick(); Clear(); Tick(); }
// Port of a painted marker from its tint (ratios survive the pulse and the fade): blue, green, yellow (G > 2B), else red.
int PortOfColor(Color c) => c.B > c.R && c.B > c.G ? 1 : c.G > c.R && c.G > c.B ? 3 : c.G > 2 * c.B ? 2 : 0;
float Radius0(NPC n) { int size = Math.Max(n.width, n.height) + 20; return size / 2; }
float ArrowOf(NPC n) { int size = Math.Max(n.width, n.height) + 20; return size < 70 ? size / 70f : 1f; }
// Painted markers: port -> (ring from the painted radius: 0 inner, 1 outer; angle offset of arrow 0 in steps of 60 degrees, the 6 sprites).
Dictionary<int, (float Ring, float Phase, float Radius, List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> Sprites)> Markers(
    List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> frame, NPC npc)
{
    var result = new Dictionary<int, (float, float, float, List<(Vector2, Color, Vector2, Texture2D, Rectangle, float, Vector2)>)>();
    float zoom = Main.GameViewMatrix.Zoom.X;
    Vector2 at = npc.Center - Main.screenPosition;
    frame = frame.Where(s => s.Texture == lockOnTexture).ToList();
    for (int k = 0; k + 6 <= frame.Count; k += 6)
    {
        var sprites = frame.GetRange(k, 6);
        // A fade at a tiny progress (float rounding, as in vanilla) is painted fully transparent: its colour names no port.
        if (sprites[0].Color.A == 0) continue;
        float radius = (sprites[0].Position - at).Length() / zoom;
        float ring = (radius - Radius0(npc)) / (Step * ArrowOf(npc));
        float phase = (sprites[0].Angle - MathHelper.Pi - Main.GlobalTimeWrappedHourly * MathHelper.TwoPi * 0.25f) / (MathHelper.Pi / 3f);
        result[PortOfColor(sprites[0].Color)] = (ring, phase, radius, sprites);
    }
    return result;
}
// Independent restatement of the vanilla formulas read from Terraria.GameInput.LockOnHelper.Draw (picked-target branch, one target,
// normal gravity), same operation order, with the Game-scale layer's zoom applied about the NPC centre.
List<(Vector2 Position, Rectangle Rect, Color Color, float Rotation, Vector2 Origin, Vector2 Scale)> Vanilla(Color favorite, NPC npc, float time, float progress, float zoom)
{
    var sprites = new List<(Vector2, Rectangle, Color, float, Vector2, Vector2)>();
    Rectangle fillFrame = new(0, 0, 40, 12), edgeFrame = new(0, 16, 40, 12);
    float twoPi = (float)Math.PI * 2f, pulse = 0.94f + (float)Math.Sin(time * twoPi) * 0.06f;
    Color fillColor = favorite; fillColor.A = 220; fillColor *= pulse;                      // full colour on the filled arrow
    Color edgeColor = favorite.MultiplyRGBA(new Color(0.75f, 0.75f, 0.75f, 1f)); edgeColor.A = 220; edgeColor *= pulse; // 75 % on the outline
    int extent = Math.Max(npc.width, npc.height) + 20;                                     // ring diameter in world px
    float shrink = extent < 70f ? 1f * (extent / 70f) : 1f;                                // smaller arrows below 70 px
    Vector2 centre = npc.Center - Main.screenPosition;
    for (int arrow = 0; arrow < 3; arrow++)
    {
        float spin = twoPi / 3f * arrow + time * twoPi * 0.25f;                              // 3 arrows, a quarter turn per second
        Vector2 offset = new Vector2(0f, extent / 2).RotatedBy(spin);
        Vector2 size = new Vector2(0.58f, 1f) * 1f * shrink * (1f + progress) / 2f * zoom;   // grows from half size while fading in
        sprites.Add((centre + offset * zoom, fillFrame, fillColor * progress, spin + (float)Math.PI, fillFrame.Size() / 2f, size));
        sprites.Add((centre + offset * zoom, edgeFrame, edgeColor * progress * progress, spin + (float)Math.PI, edgeFrame.Size() / 2f, size));
    }
    return sprites;
}
bool SameAsVanilla(List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> sprites,
    List<(Vector2 Position, Rectangle Rect, Color Color, float Rotation, Vector2 Origin, Vector2 Scale)> vanilla)
{
    if (sprites.Count != vanilla.Count) return false;
    for (int i = 0; i < sprites.Count; i++)
    {
        var a = sprites[i]; var b = vanilla[i];
        if (a.Texture != lockOnTexture || a.Rect.X != b.Rect.X || a.Rect.Y != b.Rect.Y || a.Rect.Width != b.Rect.Width || a.Rect.Height != b.Rect.Height) return false;
        if (a.Color.R != b.Color.R || a.Color.G != b.Color.G || a.Color.B != b.Color.B || a.Color.A != b.Color.A) return false;
        if (a.Angle != b.Rotation || a.Origin.X != b.Origin.X || a.Origin.Y != b.Origin.Y || a.Scale.X != b.Scale.X || a.Scale.Y != b.Scale.Y) return false;
        if (MathF.Abs(a.Position.X - b.Position.X) > 1e-3f || MathF.Abs(a.Position.Y - b.Position.Y) > 1e-3f) return false;
    }
    return true;
}
// Oriented box of one sprite (the whole 40x12 frame, a superset of its opaque pixels) and the SAT gap between two boxes (> 0 = apart).
Vector2[] Box((Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin) s)
{
    float hx = s.Rect.Width * s.Scale.X / 2f, hy = s.Rect.Height * s.Scale.Y / 2f, c = MathF.Cos(s.Angle), n = MathF.Sin(s.Angle);
    Vector2 u = new(c * hx, n * hx), v = new(-n * hy, c * hy);
    return new[] { s.Position + u + v, s.Position + u - v, s.Position - u - v, s.Position - u + v };
}
float Gap(Vector2[] a, Vector2[] b)
{
    float best = float.NegativeInfinity;
    foreach (var poly in new[] { a, b })
        for (int e = 0; e < 4; e++)
        {
            Vector2 d = poly[(e + 1) % 4] - poly[e]; float len = d.Length();
            Vector2 axis = new(-d.Y / len, d.X / len);
            float aMin = float.MaxValue, aMax = float.MinValue, bMin = float.MaxValue, bMax = float.MinValue;
            foreach (var p in a) { float x = p.X * axis.X + p.Y * axis.Y; aMin = Math.Min(aMin, x); aMax = Math.Max(aMax, x); }
            foreach (var p in b) { float x = p.X * axis.X + p.Y * axis.Y; bMin = Math.Min(bMin, x); bMax = Math.Max(bMax, x); }
            best = Math.Max(best, Math.Max(bMin - aMax, aMin - bMax));
        }
    return best;
}
// Smallest gap between arrows of different markers and between different arrows of one marker (fill/outline of one arrow share a box).
float MinGap(List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> frame)
{
    float min = float.PositiveInfinity;
    for (int i = 0; i < frame.Count; i += 2)
        for (int j = i + 2; j < frame.Count; j += 2)
            min = Math.Min(min, Gap(Box(frame[i]), Box(frame[j])));
    return min;
}

// U20-A P3 alone paints exactly what LockOnHelper.Draw paints: texture, frames, colours, pulse, spin, size and the 10-frame fade-in.
Fresh(); Press(2, GamepadButtons.DPadDown);
bool verbatim = true; float fade = 0;
for (int frame = 1; frame <= 14; frame++)
{
    Main.GlobalTimeWrappedHourly = 0.37f + frame * 0.113f; fade = MathHelper.Clamp(fade + 0.1f, 0f, 1f);
    verbatim &= SameAsVanilla(Frame(), Vanilla(Main.OurFavoriteColor, Main.npc[0], Main.GlobalTimeWrappedHourly, fade, 1f));
}
Check(verbatim, "U20-A P3 alone equals vanilla LockOnHelper.Draw (fade-in frames 1-14, pulse, spin, 16x16 NPC)");
Main.npc[0].width = 120; Main.npc[0].height = 90; Main.GlobalTimeWrappedHourly = 1.7f;
Check(SameAsVanilla(Frame(), Vanilla(Main.OurFavoriteColor, Main.npc[0], 1.7f, 1f, 1f)), "U20-A big NPC: vanilla radius and full arrow scale");
Main.GameViewMatrix.Zoom = new(2.5f, 2.5f);
Check(SameAsVanilla(Frame(), Vanilla(Main.OurFavoriteColor, Main.npc[0], 1.7f, 1f, 2.5f)), "U20-A zoom 2.5: same as the vanilla Game-scale layer");
Main.GameViewMatrix.Zoom = new(1, 1); Main.npc[0].width = Main.npc[0].height = 16;
// U20-B tints: P1 red, P2 blue, P4 green by multiply on the white texture; P3 is the untinted vanilla colour.
Fresh(); for (int port = 0; port < 4; port++) Press(port, GamepadButtons.DPadDown);
for (int frame = 0; frame < 10; frame++) Frame();
var tinted = Markers(Frame(), Main.npc[0]);
Check(tinted.Count == 4, "U20-B four markers on one enemy");
float pulseNow = 0.94f + (float)Math.Sin(Main.GlobalTimeWrappedHourly * MathHelper.TwoPi) * 0.06f;
for (int port = 0; port < 4; port++)
{
    if (!tinted.TryGetValue(port, out var m)) { Check(false, "U20-B marker painted for " + nameOf[port]); continue; }
    Color fill = tintOf[port]; fill.A = 220; fill *= pulseNow;
    Color edge = tintOf[port].MultiplyRGBA(new Color(0.75f, 0.75f, 0.75f, 1f)); edge.A = 220; edge *= pulseNow;
    bool ok = true;
    for (int i = 0; i < 6; i++)
    {
        Color want = i % 2 == 0 ? fill : edge, got = m.Sprites[i].Color;
        ok &= got.R == want.R && got.G == want.G && got.B == want.B && got.A == want.A && m.Sprites[i].Texture == lockOnTexture;
    }
    Check(ok, "U20-B exact tint " + nameOf[port] + " (fill and outline)");
}
Check(tintOf[2].R == 255 && tintOf[2].G == 231 && tintOf[2].B == 69, "U20-B P3 tint is Main.OurFavoriteColor (vanilla lock-on yellow)");
// U20b two rings (the user's sketch, 2026-10-15). By arrival, the 1st and 2nd markers share the inner ring (Terraria's own angles,
// then 60 degrees round, between them) and the 3rd and 4th the outer ring on the same two angle sets, so every outer arrow lines up
// radially with an inner one. Held markers keep their slot; only an inner ring left empty is closed, by a radial slide inward.
bool At(Dictionary<int, (float Ring, float Phase, float Radius, List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> Sprites)> m,
    int port, float ring, float phase) => m.TryGetValue(port, out var x) && MathF.Abs(x.Ring - ring) < 2e-3f && MathF.Abs(x.Phase - phase) < 1e-3f;
// U20b-C arrival order, not port order: P2, P4, P1, P3 -> inner 0, inner 60, outer 0, outer 60 degrees; earlier markers never move.
Fresh();
int[] arrival = { 1, 3, 0, 2 };
(float Ring, float Phase)[] slotAt = { (0, 0), (0, 1), (1, 0), (1, 1) };
bool order = true, apart = true;
for (int k = 0; k < 4; k++)
{
    Press(arrival[k], GamepadButtons.DPadDown);
    for (int frame = 0; frame < 10; frame++) apart &= MinGap(Frame()) > 0;
    var now = Markers(Frame(), Main.npc[0]);
    order &= now.Count == k + 1;
    for (int j = 0; j <= k; j++) order &= At(now, arrival[j], slotAt[j].Ring, slotAt[j].Phase);
    Console.WriteLine($"U20b-C {k + 1} marker(s): " + string.Join("; ", now.OrderBy(e => e.Key)
        .Select(e => $"{nameOf[e.Key]} ring {e.Value.Ring:F3} phase {e.Value.Phase:F3} radius {e.Value.Radius:F2}")));
}
Check(order, "U20b-C arrivals P2,P4,P1,P3 take inner 0, inner 60, outer 0, outer 60 degrees; earlier markers do not move");
Check(apart, "U20b-C no overlap while 1, 2, 3 and 4 markers arrive (vanilla fade-in included)");
var stacked = Markers(Frame(), Main.npc[0]);
float arrowNow = ArrowOf(Main.npc[0]), innerRadius = Radius0(Main.npc[0]), outerRadius = innerRadius + Step * arrowNow;
Check(stacked.Count == 4 && MathF.Abs(stacked[1].Radius - innerRadius) < 1e-3f && MathF.Abs(stacked[3].Radius - innerRadius) < 1e-3f
    && MathF.Abs(stacked[0].Radius - outerRadius) < 1e-3f && MathF.Abs(stacked[2].Radius - outerRadius) < 1e-3f,
    "U20b-C radii: the inner pair on Terraria's own ring radius, the outer pair RingStep x arrow scale outside it");
Check(stacked.Count == 4 && stacked.Values.All(m => m.Sprites.All(s => s.Scale.X == stacked[1].Sprites[0].Scale.X && s.Scale.Y == stacked[1].Sprites[0].Scale.Y)),
    "U20b-C every marker on both rings keeps the same arrow size");
Vector2 centreNow = Main.npc[0].Center - Main.screenPosition;
// Outer arrow j on the same spin angle as inner arrow j, on the same ray from the centre, further out.
bool Lined(int outer, int inner)
{
    if (!stacked.TryGetValue(outer, out var o) || !stacked.TryGetValue(inner, out var n)) return false;
    for (int j = 0; j < 6; j += 2)
    {
        Vector2 a = o.Sprites[j].Position - centreNow, b = n.Sprites[j].Position - centreNow;
        if (o.Sprites[j].Angle != n.Sprites[j].Angle || MathF.Abs(a.X * b.Y - a.Y * b.X) > 1e-4f * a.Length() * b.Length()
            || a.X * b.X + a.Y * b.Y <= 0 || a.Length() <= b.Length()) return false;
    }
    return true;
}
Check(Lined(0, 1) && Lined(2, 3), "U20b-C outer arrows line up radially with the inner ones (P1 behind P2, P3 behind P4), same spin");
// Six arrows per ring, 60 degrees apart, colours alternating, all on that ring's radius.
bool Alternate(int first, int second, float radius)
{
    if (!stacked.TryGetValue(first, out var a) || !stacked.TryGetValue(second, out var b)) return false;
    var arrows = a.Sprites.Where((s, i) => i % 2 == 0).Select(s => (Port: first, s.Position))
        .Concat(b.Sprites.Where((s, i) => i % 2 == 0).Select(s => (Port: second, s.Position)))
        .Select(e => (e.Port, Angle: MathF.Atan2(e.Position.Y - centreNow.Y, e.Position.X - centreNow.X), Radius: (e.Position - centreNow).Length()))
        .OrderBy(e => e.Angle).ToList();
    for (int i = 0; i < 6; i++)
    {
        var next = arrows[(i + 1) % 6];
        float step = next.Angle - arrows[i].Angle; if (step <= 0) step += MathHelper.TwoPi;
        if (next.Port == arrows[i].Port || MathF.Abs(step - MathHelper.Pi / 3f) > 1e-3f || MathF.Abs(arrows[i].Radius - radius) > 1e-3f) return false;
    }
    return true;
}
Check(Alternate(1, 3, innerRadius) && Alternate(0, 2, outerRadius), "U20b-C six arrows per ring, 60 degrees apart, colours alternating (inner P2/P4, outer P1/P3)");
Check(MinGap(Frame()) > 0, "U20b-C four markers on two rings do not overlap");
// U20b-D P4 (inner, 60 degrees) lets go: its marker fades out where it is, like vanilla's lock-on (alpha p and p^2, size (1+p)/2,
// -0.1 per drawn frame), and nobody else moves; P2 stays alone on the inner ring once it is gone.
var held = stacked;
Press(3, GamepadButtons.DPadDown);
Check(!ports[3].Enabled && ports[1].Enabled && ports[0].Enabled && ports[2].Enabled, "U20b-D setup: only P4 released");
bool still = true, fading = true; apart = true; float left = 1f;
for (int frame = 0; frame < 12; frame++)
{
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    still &= new[] { 0, 1, 2 }.All(p => m.TryGetValue(p, out var x) && x.Radius == held[p].Radius && x.Phase == held[p].Phase);
    left = MathHelper.Clamp(left - 0.1f, 0f, 1f);
    fading &= left > 0.01f
        ? m.TryGetValue(3, out var ghost) && At(m, 3, 0, 1) && MathF.Abs(ghost.Sprites[0].Scale.Y - ArrowOf(Main.npc[0]) * (1f + left) / 2f) < 1e-6f
        : !m.ContainsKey(3);
}
Check(still && apart, "U20b-D a marker letting go moves nobody: P2 inner 0, P1 outer 0, P3 outer 60 for 12 frames, no overlap");
Check(fading, "U20b-D P4's marker fades out in its own slot (inner 60) at vanilla's rate and size, then is gone");
// U20b-E P4 marking again (after its fade) fills its free inner slot (60 degrees), not the outside; nobody else moves.
Press(3, GamepadButtons.DPadDown); for (int frame = 0; frame < 10; frame++) Frame();
var back = Markers(Frame(), Main.npc[0]);
Check(back.Count == 4 && At(back, 3, 0, 1) && At(back, 1, 0, 0) && At(back, 0, 1, 0) && At(back, 2, 1, 1),
    "U20b-E P4 marking again takes the free inner slot, nobody else moves");
// U20b-F the inner ring empties: P2 lets go (P4 still inner: the outer ring stays), then P4 lets go: P4's marker fades in its slot,
// which it holds until it is gone, and only then the outer pair slides straight in at 0.1 ring per frame on its own angles.
Press(1, GamepadButtons.DPadDown);
still = true;
for (int frame = 0; frame < 12; frame++) { var m = Markers(Frame(), Main.npc[0]); still &= At(m, 3, 0, 1) && At(m, 0, 1, 0) && At(m, 2, 1, 1); }
Check(still && Markers(Frame(), Main.npc[0]).Count == 3, "U20b-F P2 lets go while P4 is still inner: the outer ring is not closed");
Press(3, GamepadButtons.DPadDown);
bool slide = true; apart = true; left = 1f; float expect = 1f; int waited = 0;
for (int frame = 0; frame < 22; frame++)
{
    left = MathHelper.Clamp(left - 0.1f, 0f, 1f);
    if (left > 0) waited++; else expect = MathF.Max(0f, expect - 0.1f);
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    slide &= At(m, 0, expect, 0) && At(m, 2, expect, 1);
}
var closed = Markers(Frame(), Main.npc[0]);
Check(slide && waited == 9 && closed.Count == 2 && At(closed, 0, 0, 0) && At(closed, 2, 0, 1) && MathF.Abs(closed[0].Radius - innerRadius) < 1e-3f,
    "U20b-F inner ring empty: P1 and P3 wait while P4 fades in its slot (9 frames), then slide straight in, 1 -> 0 in 10 frames, keeping their angles");
Check(apart, "U20b-F no overlap during the fade and the slide");
// U20b-G newcomers during a slide: P2 then P4 mark (outer, behind P1/P3), P1 and P3 let go (inner empty: they fade, then P2/P4 slide
// in) and, while P2/P4 slide, P1 and P3 mark again: each starts at least one ring outside the marker on its angles and slides with it.
Press(1, GamepadButtons.DPadDown); Press(3, GamepadButtons.DPadDown);
for (int frame = 0; frame < 10; frame++) Frame();
var outerPair = Markers(Frame(), Main.npc[0]);
Check(outerPair.Count == 4 && At(outerPair, 0, 0, 0) && At(outerPair, 2, 0, 1) && At(outerPair, 1, 1, 0) && At(outerPair, 3, 1, 1),
    "U20b-G setup: P2/P4 take the outer slots behind P1/P3");
Press(0, GamepadButtons.DPadDown); Press(2, GamepadButtons.DPadDown);
for (int frame = 0; frame < 12; frame++) Frame();
var midway = Markers(Frame(), Main.npc[0]);
Check(midway.Count == 2 && midway[1].Ring > 0.55f && midway[1].Ring < 0.85f && MathF.Abs(midway[1].Ring - midway[3].Ring) < 1e-3f,
    "U20b-G setup: after P1/P3 faded, P2/P4 are sliding in");
Press(0, GamepadButtons.DPadDown); Frame(); Press(2, GamepadButtons.DPadDown);
bool together = true; apart = true;
for (int frame = 0; frame < 16; frame++)
{
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    together &= m.Count == 4 && m[0].Ring - m[1].Ring > 1 - 2e-3f && m[2].Ring - m[3].Ring > 1 - 2e-3f
        && MathF.Abs(m[0].Phase - m[1].Phase) < 1e-3f && MathF.Abs(m[2].Phase - m[3].Phase) < 1e-3f;
}
var settled = Markers(Frame(), Main.npc[0]);
Check(together && apart, "U20b-G newcomers during a slide stay one ring outside the marker on their angles at every frame, no overlap");
Check(settled.Count == 4 && At(settled, 1, 0, 0) && At(settled, 3, 0, 1) && At(settled, 0, 1, 0) && At(settled, 2, 1, 1),
    "U20b-G settles with P2/P4 inner and P1/P3 outer");
// U20b-G2 a lone outer marker sliding in (after the inner pair faded) while a newcomer takes the free inner slot beside it: no overlap.
Press(2, GamepadButtons.DPadDown); for (int frame = 0; frame < 12; frame++) Frame();
Press(1, GamepadButtons.DPadDown); Press(3, GamepadButtons.DPadDown); for (int frame = 0; frame < 12; frame++) Frame();
Press(2, GamepadButtons.DPadDown);
bool beside = true; apart = true;
for (int frame = 0; frame < 12; frame++)
{
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    beside &= m.Count == 2 && At(m, 2, 0, 1) && m.TryGetValue(0, out var lone) && MathF.Abs(lone.Phase) < 1e-3f;
}
var pair = Markers(Frame(), Main.npc[0]);
Check(beside && apart && At(pair, 0, 0, 0) && At(pair, 2, 0, 1),
    "U20b-G2 P3 takes the free inner slot at once beside the sliding P1, which ends on Terraria's own ring; no overlap");
// U20b-H changing target: from P2/P4 inner + P1/P3 outer, P1 cycles to NPC 1, where it is alone (Terraria's own ring) and nobody
// moves on NPC 0. P2 follows it: it takes the 60-degree inner slot there, and NPC 0 keeps P4 inner, P3 outer (no ring is empty).
Fresh();
foreach (int port in arrival) { Press(port, GamepadButtons.DPadDown); for (int frame = 0; frame < 3; frame++) Frame(); }
for (int frame = 0; frame < 10; frame++) Frame();
Press(0, GamepadButtons.DPadRight);
Check(ports[0].Target == 1 && ports[2].Target == 0, "U20b-H setup: P1 moved to NPC 1");
for (int frame = 0; frame < 12; frame++) Frame();
var onOne = Markers(Frame(), Main.npc[1]);
var onZero = Markers(Frame(), Main.npc[0]);
Check(At(onOne, 0, 0, 0) && MathF.Abs(onOne[0].Radius - Radius0(Main.npc[1])) < 1e-3f, "U20b-H P1 alone on its new enemy gets Terraria's own ring");
Check(At(onZero, 1, 0, 0) && At(onZero, 3, 0, 1) && At(onZero, 2, 1, 1), "U20b-H on the old enemy nobody moves (P2, P4 inner; P3 outer)");
Press(1, GamepadButtons.DPadRight);
for (int frame = 0; frame < 12; frame++) Frame();
onOne = Markers(Frame(), Main.npc[1]); onZero = Markers(Frame(), Main.npc[0]);
Check(ports[1].Target == 1 && At(onOne, 0, 0, 0) && At(onOne, 1, 0, 1), "U20b-H P2 joins P1 on NPC 1 in the inner 60-degree slot");
Check(At(onZero, 3, 0, 1) && At(onZero, 2, 1, 1), "U20b-H NPC 0 keeps P4 inner and P3 outer: a ring that is not empty is not closed");
// U20b-I off screen: nothing painted on NPC 0; back on screen the same slots return (no jump) with a fresh vanilla fade-in.
Main.npc[0].position = new(2100, 800); Tick();
var away = Markers(Frame(), Main.npc[0]);
Check(away.Count == 2 && away.ContainsKey(0) && away.ContainsKey(1) && ports[2].Target == 0 && ports[2].Enabled && ports[3].Target == 0,
    "U20b-I remembered off-screen locks paint nothing (P1 and P2 on NPC 1 still do)");
for (int frame = 0; frame < 10; frame++) Frame();
Main.npc[0].position = new(1100, 800); Tick();
var again = Markers(Frame(), Main.npc[0]);
Check(At(again, 3, 0, 1) && At(again, 2, 1, 1), "U20b-I back on screen: the same slots (P4 inner 60, P3 outer 60), no jump");
Check(again.TryGetValue(2, out var p3back) && MathF.Abs(p3back.Sprites[0].Scale.Y - ArrowOf(Main.npc[0]) * 1.1f / 2f) < 1e-6f,
    "U20b-I back on screen after 10+ frames away: the vanilla fade-in restarts (first frame 0.1)");
// U20-H drawing never changes who is marked or the native aim.
var before = ports.Select(p => (p.Enabled, p.Target, p.TargetGeneration)).ToArray();
var nativeBefore = NativeAutoAim.Targets.ToArray();
for (int frame = 0; frame < 60; frame++) { Main.GlobalTimeWrappedHourly += 1 / 60f; Frame(); }
Check(before.SequenceEqual(ports.Select(p => (p.Enabled, p.Target, p.TargetGeneration))) && nativeBefore.SequenceEqual(NativeAutoAim.Targets),
    "U20-H 60 drawn frames leave every port's lock and native aim untouched");
// R1-01: identity history belongs to Prepare, including updates with no Draw at all.
// A field missing from older code (the U20b control run) reads as zeros, so its checks fail instead of crashing the run.
T[] Visual<T>(string field) => (T[])typeof(AutoAimSystem).GetField(field,
    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) ?? new T[4];
foreach (bool hideUi in new[] { true, false })
{
    Fresh();
    if (hideUi) Main.hideUI = true;
    else Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.Common.Configs.EngineConfig>().ShowAutoAimMarker = false;
    Press(3, GamepadButtons.DPadDown); Tick(); Tick();
    Press(0, GamepadButtons.DPadDown);
    Check(Visual<long>("MarkArrival")[3] < Visual<long>("MarkArrival")[0],
        "R1-01 arrivals recorded before Draw, hidden UI=" + hideUi);
    Frame(); // guard returns, without losing the update history
    Main.hideUI = false; Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.Common.Configs.EngineConfig>().ShowAutoAimMarker = true;
    var resumed = Markers(Frame(), Main.npc[0]);
    Check(resumed.Count == 2 && At(resumed, 3, 0, 0) && At(resumed, 0, 0, 1),
        "R1-01 P4 before P1 survives hidden drawing (P4 inner 0, P1 inner 60), hidden UI=" + hideUi);
}
// The fade of every fading-marker entry (U20b fade-out); missing in older code (control run), which then reads as a failure.
float[] GoneFades()
{
    var gone = (Array)typeof(AutoAimSystem).GetField("Gone", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null);
    if (gone == null) return new[] { -1f };
    var fadeField = gone.GetType().GetElementType()!.GetField("Fade")!;
    return Enumerable.Range(0, gone.Length).Select(i => (float)fadeField.GetValue(gone.GetValue(i))!).ToArray();
}
Fresh(); Press(3, GamepadButtons.DPadDown); Press(0, GamepadButtons.DPadDown);
for (int f = 0; f < 10; f++) Frame();
long priorArrival = Visual<long>("MarkArrival")[3];
Press(3, GamepadButtons.DPadDown); Press(3, GamepadButtons.DPadDown);
// U20b fade-out: the release leaves P4's marker fading in place, and marking the same NPC again (here with no Draw in between) takes it
// back as it is, like vanilla's progress turning round, so nothing visible changes. The arrival is still renewed (R1-01).
Check(Visual<long>("MarkArrival")[3] > priorArrival && Visual<float>("MarkFade")[3] == 1 && Visual<int>("MarkSlot")[3] == 0 && GoneFades().All(v => v == 0),
    "R1-01 (U20b) release/re-mark same NPC without Draw renews arrival and takes its fading marker back in place (fade 1, slot 0)");
for (int f = 0; f < 12; f++) Frame();
var renewed = Markers(Frame(), Main.npc[0]);
Check(renewed.Count == 2 && At(renewed, 3, 0, 0) && At(renewed, 0, 0, 1),
    "R1-01 (U20b) after the re-mark P4 is where it was; the retained P1 does not move");
priorArrival = Visual<long>("MarkArrival")[0];
Press(0, GamepadButtons.DPadRight); Press(0, GamepadButtons.DPadLeft);
Check(ports[0].Target == 0 && Visual<long>("MarkArrival")[0] > priorArrival && Visual<float>("MarkFade")[0] == 1 && Visual<int>("MarkSlot")[0] == 1
    && GoneFades().All(v => v == 0), "R1-01 (U20b) A-B-A without Draw renews arrival; the marker on A is taken back in place");
Press(3, GamepadButtons.DPadDown); Frame();
Check(GoneFades().Count(v => v > 0) == 1, "R1-01 setup: P4's released marker is fading");
system.OnWorldUnload();
Check(Visual<int>("MarkTarget").All(v => v == -1) && Visual<ulong>("MarkGeneration").All(v => v == 0)
    && Visual<long>("MarkArrival").All(v => v == 0) && Visual<float>("MarkFade").All(v => v == 0)
    && Visual<int>("MarkSlot").All(v => v == -1) && Visual<float>("MarkRing").All(v => v == -1) && GoneFades().All(v => v == 0),
    "R1-01 world unload clears every visual array (fading markers too) without Draw");
Tick(); Clear(); Tick(); TapDown();
Check(ports.All(p => p.Enabled) && Visual<long>("MarkArrival").SequenceEqual(new long[] { 1, 2, 3, 4 }),
    "R1-01 new session with same live NPCs restarts arrival counter; same-update tie uses port order");
// U20b-K fade-out (the user's answer to U20's question 3: a released marker fades out like vanilla's lock-on, not at once).
// K1 P3 alone lets go: the next frames are exactly vanilla's lock-on fading out (LockOnHelper.Draw with _drawProgress going down 0.1
// per drawn frame: alpha p and p^2, size (1+p)/2, same pulse and spin), then nothing.
Fresh(); Press(2, GamepadButtons.DPadDown);
for (int frame = 0; frame < 10; frame++) Frame();
Press(2, GamepadButtons.DPadDown);
bool vanillaOut = !ports[2].Enabled; float outP = 1f; int outFrames = 0;
for (int frame = 1; frame <= 12; frame++)
{
    Main.GlobalTimeWrappedHourly = 0.41f + frame * 0.097f; outP = MathHelper.Clamp(outP - 0.1f, 0f, 1f);
    var f = Frame();
    if (outP > 0) outFrames++;
    vanillaOut &= outP > 0 ? SameAsVanilla(f, Vanilla(Main.OurFavoriteColor, Main.npc[0], Main.GlobalTimeWrappedHourly, outP, 1f)) : f.Count == 0;
}
Check(vanillaOut && outFrames == 9, "U20b-K1 P3 letting go fades out exactly like vanilla LockOnHelper.Draw (9 drawn frames, 0.9 to 0.1), then nothing");
// K2 marking the same enemy again during the fade takes the marker back where it is: the progress turns round (vanilla), one marker.
Fresh(); Press(0, GamepadButtons.DPadDown); for (int frame = 0; frame < 10; frame++) Frame();
Press(0, GamepadButtons.DPadDown); float turnP = 1f;
for (int frame = 0; frame < 3; frame++) { Frame(); turnP = MathHelper.Clamp(turnP - 0.1f, 0f, 1f); }
Press(0, GamepadButtons.DPadDown);
bool turned = ports[0].Enabled && ports[0].Target == 0;
for (int frame = 0; frame < 5; frame++)
{
    turnP = MathHelper.Clamp(turnP + 0.1f, 0f, 1f);
    var f = Frame(); var m = Markers(f, Main.npc[0]);
    turned &= f.Count == 6 && At(m, 0, 0, 0) && MathF.Abs(m[0].Sprites[0].Scale.Y - ArrowOf(Main.npc[0]) * (1f + turnP) / 2f) < 1e-6f;
}
Check(turned, "U20b-K2 P1 marking the same enemy during its fade takes the marker back in place: it grows again from 0.7, no second marker");
// K3 a fading marker holds its slot: P2 (inner 0) lets go and P3 arrives during the fade: P3 takes the next free slot (outer 60), not
// P2's; after the fade the next arrival (P2 again) gets inner 0.
Fresh();
foreach (int port in new[] { 1, 3, 0 }) { Press(port, GamepadButtons.DPadDown); for (int frame = 0; frame < 3; frame++) Frame(); }
for (int frame = 0; frame < 10; frame++) Frame();
Press(1, GamepadButtons.DPadDown); Frame(); Frame();
Press(2, GamepadButtons.DPadDown);
bool holds = true; apart = true;
for (int frame = 0; frame < 12; frame++)
{
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    holds &= At(m, 2, 1, 1) && At(m, 3, 0, 1) && At(m, 0, 1, 0) && (frame >= 6 || At(m, 1, 0, 0));
}
Press(1, GamepadButtons.DPadDown); for (int frame = 0; frame < 10; frame++) Frame();
var refilled = Markers(Frame(), Main.npc[0]);
Check(holds && apart && refilled.Count == 4 && At(refilled, 1, 0, 0) && At(refilled, 2, 1, 1),
    "U20b-K3 a fading marker holds its slot: P3 arriving during P2's fade goes to outer 60; P2 marking after the fade gets inner 0");
// K4 P1 cycles to NPC 1: its marker on NPC 0 fades there while the new one grows on NPC 1 (both painted). NPC 1 then dies: that
// marker fades where it died while P1 moves on to the next enemy.
float From(List<(Vector2 Position, Color Color, Vector2 Scale, Texture2D Texture, Rectangle Rect, float Angle, Vector2 Origin)> sprites, int first, Vector2 world)
    => (sprites[first].Position - (world - Main.screenPosition)).Length();
Fresh(); Press(0, GamepadButtons.DPadDown); for (int frame = 0; frame < 10; frame++) Frame();
Press(0, GamepadButtons.DPadRight);
var two = Frame().Where(s => s.Texture == lockOnTexture).ToList();
bool cycled = ports[0].Target == 1 && two.Count == 12
    && MathF.Abs(From(two, 0, Main.npc[0].Center) - Radius0(Main.npc[0])) < 1e-3f && MathF.Abs(two[0].Scale.Y - ArrowOf(Main.npc[0]) * 1.9f / 2f) < 1e-5f
    && MathF.Abs(From(two, 6, Main.npc[1].Center) - Radius0(Main.npc[1])) < 1e-3f && MathF.Abs(two[6].Scale.Y - ArrowOf(Main.npc[1]) * 1.1f / 2f) < 1e-5f;
// The fading marker follows its enemy while it is the same one (vanilla draws at the NPC's centre).
Main.npc[0].position += new Vector2(30, -20);
var moved = Frame().Where(s => s.Texture == lockOnTexture).ToList();
cycled &= moved.Count == 12 && MathF.Abs(From(moved, 0, Main.npc[0].Center) - Radius0(Main.npc[0])) < 1e-3f;
Main.npc[0].position -= new Vector2(30, -20);
for (int frame = 0; frame < 10; frame++) Frame();
var one = Frame().Where(s => s.Texture == lockOnTexture).ToList();
Check(cycled && one.Count == 6 && MathF.Abs(From(one, 0, Main.npc[1].Center) - Radius0(Main.npc[1])) < 1e-3f,
    "U20b-K4 cycling: the old marker fades on NPC 0 (following it) while the new one grows on NPC 1, then only NPC 1's remains");
Vector2 diedAt = Main.npc[1].Center;
Main.npc[1].life = 0; Tick();
var afterDeath = Frame().Where(s => s.Texture == lockOnTexture).ToList();
bool died = ports[0].Enabled && ports[0].Target != 1 && afterDeath.Count == 12
    && MathF.Abs(From(afterDeath, 0, diedAt) - Radius0(Main.npc[1])) < 1e-3f && MathF.Abs(afterDeath[0].Scale.Y - ArrowOf(Main.npc[1]) * 1.9f / 2f) < 1e-5f;
for (int frame = 0; frame < 11; frame++) Frame();
Check(died && Frame().Count(s => s.Texture == lockOnTexture) == 6, "U20b-K4 the marked enemy dying: its marker fades where it died while P1 moves on");
// K5 with the interface hidden nothing is drawn and the fade waits (vanilla's layer is not drawn either); shown again it goes on.
Fresh(); Press(0, GamepadButtons.DPadDown); for (int frame = 0; frame < 10; frame++) Frame();
Press(0, GamepadButtons.DPadDown); Frame();
Main.hideUI = true; bool hiddenNone = true;
for (int frame = 0; frame < 5; frame++) hiddenNone &= Frame().Count == 0;
Main.hideUI = false;
var goesOn = Frame();
Check(hiddenNone && goesOn.Count == 6 && MathF.Abs(goesOn[0].Scale.Y - ArrowOf(Main.npc[0]) * (1f + (1f - 0.1f - 0.1f)) / 2f) < 1e-5f,
    "U20b-K5 hidden interface: the fade waits (0.9) and goes on when shown (0.8)");
// K6 a marker let go in the middle of a slide fades where it stopped (ring 0.8); a newcomer on its angles stays one ring outside it.
Fresh();
foreach (int port in arrival) { Press(port, GamepadButtons.DPadDown); for (int frame = 0; frame < 3; frame++) Frame(); }
for (int frame = 0; frame < 10; frame++) Frame();
Press(1, GamepadButtons.DPadDown); Press(3, GamepadButtons.DPadDown); for (int frame = 0; frame < 11; frame++) Frame();
Press(0, GamepadButtons.DPadDown);
var stopped = Markers(Frame(), Main.npc[0]);
bool behind = At(stopped, 0, 0.8f, 0) && At(stopped, 2, 0.7f, 1); apart = true; int behindFrames = 0;
Press(1, GamepadButtons.DPadDown);
for (int frame = 0; frame < 24; frame++)
{
    var f = Frame(); var m = Markers(f, Main.npc[0]); apart &= MinGap(f) > 0;
    if (m.ContainsKey(0)) { behindFrames++; behind &= At(m, 0, 0.8f, 0) && At(m, 1, m[1].Ring, 0) && m[1].Ring - m[0].Ring > 1 - 2e-3f; }
}
var after = Markers(Frame(), Main.npc[0]);
Check(behind && apart && behindFrames >= 7 && At(after, 1, 1, 0) && At(after, 2, 0, 1),
    "U20b-K6 P1 let go mid-slide fades at ring 0.8; P2 arriving behind it stays one ring outside, then settles on the outer ring");
// U20b-J every fade and slide of U20b-D..K at the tight enemy sizes (1-80 px: smallest arrows, integer radius) and larger ones, zoom 1
// and 3: arrivals, releases (markers fading in their slots), come-backs during a fade, slides and newcomers during slides never overlap.
float SlideGap(int size, float zoom)
{
    Fresh(); Main.npc[0].width = size; Main.npc[0].height = 1; Main.GameViewMatrix.Zoom = new(zoom, zoom);
    float worst = float.PositiveInfinity;
    void Watch(int frames) { for (int i = 0; i < frames; i++) { var f = Frame(); if (f.Count > 6) worst = Math.Min(worst, MinGap(f) / zoom); } }
    void Tap(int port) => Press(port, GamepadButtons.DPadDown);
    foreach (int port in arrival) { Tap(port); Watch(3); }
    Watch(10);                                          // P2 P4 inner, P1 P3 outer
    Tap(3); Watch(4); Tap(3); Watch(12);                // P4 lets go and comes back during its fade (taken back in place)
    Tap(1); Tap(3); Watch(13);                          // inner empties: P2/P4 fade in their slots, then P1/P3 slide in
    Tap(1); Watch(1); Tap(3); Watch(14);                // newcomers behind the sliding pair
    Tap(2); Watch(3); Tap(0); Watch(13);                // P3 fades (holds slot 1), P1 fades: then P2/P4 slide in
    Tap(0); Watch(1); Tap(2); Watch(14);                // newcomers behind them
    Tap(2); Watch(12); Tap(1); Tap(3); Watch(12);       // P3 gone; P2/P4 fade; P1 alone slides in
    Tap(2); Watch(14);                                  // P3 takes the inner slot beside it
    Tap(0); Watch(5); Tap(1); Watch(1); Tap(3); Watch(14); // P1 fades in slot 0: P2 and P4 arrive outside during the fade
    Tap(2); Watch(11); Tap(1); Watch(1); Tap(0); Watch(24); // inner empty: P2/P4 slide in; P2 lets go mid-slide (0.8), P1 arrives behind its fade
    Main.GameViewMatrix.Zoom = new(1, 1); Main.npc[0].width = Main.npc[0].height = 16;
    return worst;
}
float slideWorst = float.PositiveInfinity; int scenarios = 0;
foreach (float zoom in new[] { 1f, 3f })
    foreach (int size in Enumerable.Range(1, 80).Concat(new[] { 100, 150, 200, 300, 600 })) { slideWorst = Math.Min(slideWorst, SlideGap(size, zoom)); scenarios++; }
Console.WriteLine($"U20b-J {scenarios} fade/slide scenarios: smallest gap between arrows {slideWorst:F3} world px");
Check(slideWorst > 0, "U20b-J arrivals, fades, come-backs, slides and newcomers never overlap (sizes 1-80, 100-600, zoom 1 and 3)");
// U20-I (U20b: on two rings) no overlap for 1-4 markers over every enemy size 1..600 px, a full spin period and two zooms.
foreach (int count in new[] { 1, 2, 3, 4 })
{
    Fresh();
    foreach (int port in new[] { 2, 0, 3, 1 }.Take(count)) { Press(port, GamepadButtons.DPadDown); Frame(); }
    for (int frame = 0; frame < 10; frame++) Frame();
    float worst = float.PositiveInfinity; int painted = 0; bool all = true;
    foreach (float zoom in new[] { 1f, 3f })
    {
        Main.GameViewMatrix.Zoom = new(zoom, zoom);
        for (int size = 1; size <= 600; size++)
        {
            Main.npc[0].width = size; Main.npc[0].height = 1;
            for (int tick = 0; tick < 80; tick += 2)
            {
                Main.GlobalTimeWrappedHourly = 5f + tick / 60f; // 80 ticks = one 120-degree turn of the 3-arrow pattern
                var f = Frame(); painted++;
                all &= f.Count == 6 * count;
                if (count > 1 || f.Count > 0) worst = Math.Min(worst, MinGap(f) / zoom);
            }
        }
    }
    Main.GameViewMatrix.Zoom = new(1, 1); Main.npc[0].width = Main.npc[0].height = 16;
    Console.WriteLine($"U20-I {count} marker(s): {painted} frames, smallest gap between arrows {worst:F3} world px");
    Check(all && worst > 0, $"U20-I {count} marker(s): never overlap (sizes 1-600, zoom 1 and 3, full turn)");
}

// ---------------------------------------------------------------- R21 through production Prepare/Draw/native
// Auto Aim Assist Mode: one second of the toggle binding flips the port's mode, saved with the in-world character
// (AutoAimAssistPlayer); a shorter press is the R25/U11 tap; in the mode the marker is re-assigned instead of cancelled.
// HudSystem.Map {2,0,3,1}: slot 0 -> P3, slot 1 -> P1, slot 2 -> P4, slot 3 -> P2; slot i reads pad i (slot 0: keyboard too).
int SlotOfPort(int port) => Array.IndexOf(HudSystem.Map, port);
void HoldPad(int pad, int updates) { MeleeGamepads.Pads[pad].Buttons = GamepadButtons.DPadDown; for (int i = 0; i < updates; i++) Tick(); }
void ReleasePads() { Clear(); Tick(); }
bool Mode(int port) => AutoAimAssistPlayer.IsOn(port);
(bool, int, ulong)[] Locks() => ports.Select(p => (p.Enabled, p.Target, p.TargetGeneration)).ToArray();
List<(string Text, Vector2 Position, Color Color)> Hints() { Utils.Labels.Clear(); Frame(); return Utils.Labels.ToList(); }
bool Same(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;
// autoaim-self: Setup's own tap turns every port's aim ON, and each such change now shows "Pn Auto Aim ON" under the feet for 1.5 s.
// The R21 rows below count the MODE's hint, so they start once those notices are over (the timers are only expired, nothing else).
void QuietHints()
{
    foreach (string name in new[] { "HintUpdates", "AimHintUpdates" })
        Array.Clear((int[])typeof(AutoAimSystem).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!);
}
EngineSession R21Setup(Player who = null)
{
    Main.LocalPlayer = who ?? new Player(); LocalParticipantRegistry.LocalIsEphemeral = false;
    // g46: these rows start from an explicit OFF, so the first hold turns the mode ON. The product default is ON.
    Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
    Main.hideUI = false; Main.screenPosition = new(0, 0); Main.GameViewMatrix.Zoom = new(1, 1);
    var world = Setup(); // four visible NPCs 0-3; Setup's own tap leaves every port on NPC 0
    QuietHints();
    return world;
}
void NewWorld(Player who)
{
    system.OnWorldUnload(); Main.LocalPlayer = who;
    var world = EngineDriver.Session = new EngineSession { State = new State { Exists = 1, Facing = 1, CharKind = 8 } };
    for (int slot = 1; slot < 4; slot++) world.OtherStates[slot] = world.State;
    Tick();
}

// R21-A one second held toggles once, touches no marker, and its release is nothing.
R21Setup();
int p1Slot = SlotOfPort(0), p2Slot = SlotOfPort(1), p4Slot = SlotOfPort(3);
var heldLocks = Locks();
HoldPad(p2Slot, 59);
Check(!Mode(1) && Locks().SequenceEqual(heldLocks) && Hints().Count == 0, "R21-A 59 held updates: no toggle yet, every marker untouched");
Tick();
Check(Mode(1) && !Mode(0) && !Mode(2) && !Mode(3), "R21-A the 60th held update (one second) toggles P2's mode only");
Check(Locks().SequenceEqual(heldLocks) && Rings() == 4 && NativeAutoAim.Targets.All(t => t.Enabled), "R21-A the hold never touches a marker or the aim");
var hint = Hints();
Check(hint.Count == 1 && hint[0].Text == "P2 Auto Aim Assist Mode ON" && Same(hint[0].Color, tintOf[1]),
    "R21-A hint 'P2 Auto Aim Assist Mode ON' in P2's lock-on blue");
Check(hint.Count == 1 && hint[0].Position.X == 1000 && hint[0].Position.Y == 1010, "R21-A the hint sits under the fighter's feet");
HoldPad(p2Slot, 60);
Check(Mode(1), "R21-A holding two seconds does not toggle again");
ReleasePads();
Check(Mode(1) && Locks().SequenceEqual(heldLocks), "R21-A the release after a hold is no tap");
// R21-B a shorter press is the old tap, also in the mode; Down OFF in the mode does not search again.
HoldPad(p2Slot, 59); ReleasePads();
Check(Mode(1) && !ports[1].Enabled && ports[0].Enabled && ports[2].Enabled && ports[3].Enabled,
    "R21-B 59 updates then release: ONE tap (P2's visible ring released), the mode stays");
for (int i = 0; i < 5; i++) Tick();
Check(!ports[1].Enabled && Rings() == 3, "R21-B switched off by Down in the mode: no searching by itself");
HoldPad(p2Slot, 1); ReleasePads();
Check(ports[1].Enabled && ports[1].Target == 0 && Rings() == 4, "R21-B the next tap switches it on and marks");
// R21-C the hint: 90 updates (1.5 s), under Terraria's interface switch, also with the marker hidden by config.
R21Setup();
HoldPad(p1Slot, 60);
hint = Hints();
Check(hint.Count == 1 && hint[0].Text == "P1 Auto Aim Assist Mode ON" && Same(hint[0].Color, tintOf[0]), "R21-C P1's hint in P1's lock-on red");
ReleasePads();
for (int i = 0; i < 88; i++) Tick();
Check(Hints().Count == 1, "R21-C the hint lasts 90 updates (1.5 s)");
Tick();
Check(Hints().Count == 0, "R21-C then it goes");
HoldPad(p1Slot, 60);
Main.hideUI = true; Check(Hints().Count == 0, "R21-C hidden with Terraria's interface"); Main.hideUI = false;
var markerConfig = Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.Common.Configs.EngineConfig>();
markerConfig.ShowAutoAimMarker = false; hint = Hints(); markerConfig.ShowAutoAimMarker = true;
Check(!Mode(0) && hint.Count == 1 && hint[0].Text == "P1 Auto Aim Assist Mode OFF", "R21-C the OFF hint, shown even with the marker hidden by config");
ReleasePads();
// R21-D the mode through Prepare: waits on an empty screen, marks the enemy entering view, keeps it until dead or off screen.
R21Setup();
HoldPad(p1Slot, 60); ReleasePads();
Check(Mode(0) && ports[0].Target == 0, "R21-D setup: P1 in the mode keeps its lock");
for (int i = 0; i < 4; i++) Main.npc[i].life = 0;
Tick();
Check(ports[0].Enabled && ports[0].Target == -1 && !NativeAutoAim.Targets[p1Slot].Enabled && Rings() == 0,
    "R21-D everything dead: P1 waits armed (no ring, no aim)");
Check(ports.Skip(1).All(p => !p.Enabled), "R21-D the normal ports switch off (U11)");
Main.npc[5] = new NPC { whoAmI = 5, active = true, type = 1, position = new(2100, 800) }; Tick();
Check(ports[0].Enabled && ports[0].Target == -1, "R21-D an enemy off screen is not taken");
Main.npc[5].position = new(1300, 800); Tick();
Check(ports[0].Target == 5 && Rings() == 1 && NativeAutoAim.Targets[p1Slot].Enabled, "R21-D the enemy coming on screen is marked and aimed at, no press");
Check(ports.Skip(1).All(p => !p.Enabled), "R21-D the normal ports never arm themselves");
Main.npc[6] = new NPC { whoAmI = 6, active = true, type = 1, boss = true, position = new(1050, 800) }; Tick();
Check(ports[0].Target == 5, "R21-D an on-screen lock is kept: a nearer boss never takes it");
Main.npc[5].position = new(2100, 800); Tick();
Check(ports[0].Target == 6 && Rings() == 1 && NativeAutoAim.Targets[p1Slot].Enabled, "R21-D the lock leaving the screen goes at once to the best enemy on screen");
Main.screenPosition = new(1200, 0); Tick();
Check(ports[0].Target == 5, "R21-D the camera leaving the lock behind re-assigns it too");
Main.screenPosition = new(0, 0); Tick();
Check(ports[0].Target == 6, "R21-D and back");
Main.npc[6].position = new(2200, 800); Tick();
Check(ports[0].Enabled && ports[0].Target == 6 && Rings() == 0 && !NativeAutoAim.Targets[p1Slot].Enabled,
    "R21-D nobody on screen: the lock that left stays remembered, never aimed at");
Main.npc[6].position = new(1050, 800); Tick();
Check(ports[0].Target == 6 && Rings() == 1 && NativeAutoAim.Targets[p1Slot].Enabled, "R21-D it comes back with its ring and aim");
Main.npc[6].life = 0; Main.npc[5].position = new(2100, 800); Tick();
Check(ports[0].Enabled && ports[0].Target == -1 && Rings() == 0, "R21-D its death with nobody on screen: searching, not OFF (the U11 exception)");
Main.npc[5].position = new(1300, 800); Main.npc[7] = new NPC { whoAmI = 7, active = true, type = 1, position = new(1500, 800) }; Tick();
Check(ports[0].Target == 5, "R21-D the next enemy on screen is marked by the usual policy");
MeleeGamepads.Pads[p1Slot].Buttons = GamepadButtons.DPadRight; Tick(); ReleasePads();
Check(ports[0].Target == 7, "R21-D Right cycles in the mode");
MeleeGamepads.Pads[p1Slot].Buttons = GamepadButtons.DPadLeft; Tick(); ReleasePads();
Check(ports[0].Target == 5 && ports.Skip(1).All(p => !p.Enabled), "R21-D Left cycles back; the other ports untouched");
// R21-E a gate or a controller change mid-hold cancels it: no toggle, no tap (no fake release), released in the gate or after.
// Gates seen INSIDE Prepare. In single player a focus loss or auto-pause stops Prepare itself (Main.DoUpdate returns first), and
// so does the F8 cursor in a normal session (EngineDriver.PreUpdate); those real pauses are R21-K. The focus row is the defensive
// guard; the cursor row is reachable through the companions-only step (PreUpdatePlayers), which the cursor does not stop.
var gatesR21 = new (string Name, Action<bool> Set)[]
{
    ("focus flag (defensive)", off => Main.hasFocus = !off),
    ("unfocused cached poll", off => MeleeGamepads.LastPollFocused = !off),
    ("disconnect", off => MeleeGamepads.Pads[p4Slot].Connected = !off),
    ("CSS lock", off => MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked = off),
    ("cursor (companions-only step)", off => MeleeCursorSystem.Active = off),
};
foreach (var gate in gatesR21)
foreach (bool releasedInGate in new[] { false, true })
{
    R21Setup();
    var locks = Locks();
    HoldPad(p4Slot, 30); gate.Set(true); Tick();
    if (releasedInGate) { Clear(); Tick(); gate.Set(false); Tick(); }
    else { gate.Set(false); HoldPad(p4Slot, 40); ReleasePads(); }
    Check(!Mode(3) && Locks().SequenceEqual(locks), $"R21-E {gate.Name} mid-hold (released {(releasedInGate ? "in" : "after")} it): no toggle, no tap");
    HoldPad(p4Slot, 60); ReleasePads();
    Check(Mode(3) && Locks().SequenceEqual(locks), $"R21-E {gate.Name}: a clean hold afterwards toggles P4's mode");
}
R21Setup();
var beforeSwap = Locks();
HoldPad(p4Slot, 30); LocalPads.Controllers[p4Slot] = 0; HoldPad(p4Slot, 40); ReleasePads(); LocalPads.Controllers[p4Slot] = p4Slot; Tick();
Check(!Mode(3) && Locks().SequenceEqual(beforeSwap), "R21-E a controller reassigned mid-hold: no toggle, no tap");
R21Setup();
Main.drawingPlayerChat = true; Main.keyState = new(Keys.O); for (int i = 0; i < 60; i++) Tick(); ReleasePads(); Main.drawingPlayerChat = false;
Check(!Mode(HudSystem.PortOf(0)), "R21-E holding O for one second while typing in the chat toggles nothing");
// R21-F the preference belongs to the port, not to the controller; the keyboard O key is the local player's.
R21Setup();
HoldPad(p2Slot, 60); ReleasePads();
(LocalPads.Controllers[p4Slot], LocalPads.Controllers[p2Slot]) = (p2Slot, p4Slot); Tick(); Tick();
Check(Mode(1) && !Mode(3), "R21-F swapping two controllers: each mode stays with its port");
HoldPad(p2Slot, 60); ReleasePads();
Check(Mode(1) && Mode(3), "R21-F P2's old controller, now P4's, toggles P4's mode only");
HoldPad(p4Slot, 60); ReleasePads();
Check(!Mode(1) && Mode(3), "R21-F P2's new controller toggles P2's mode");
(LocalPads.Controllers[p4Slot], LocalPads.Controllers[p2Slot]) = (p4Slot, p2Slot);
R21Setup();
Main.keyState = new(Keys.O); for (int i = 0; i < 60; i++) Tick(); ReleasePads();
Check(Mode(HudSystem.PortOf(0)) && Enumerable.Range(0, 4).Count(Mode) == 1 && ports[HudSystem.PortOf(0)].Enabled,
    "R21-F holding O one second toggles the local player's port only (the release is no tap)");
// R21-G saved with the in-world character: only the ports' modes; loaded in the next game.
// g46: R21Setup recorded an explicit OFF, so the holds below turn P2 and P4 ON. A new character starts ON.
var character = new Player();
R21Setup(character);
HoldPad(p2Slot, 60); ReleasePads(); HoldPad(p4Slot, 60); ReleasePads();
HoldPad(p1Slot, 30); // a hold in progress while the game saves
var tag = new Terraria.ModLoader.IO.TagCompound();
character.GetModPlayer<AutoAimAssistPlayer>().SaveData(tag);
ReleasePads();
Check(tag.Count == 1 && tag.ContainsKey("autoAimAssistOffPorts") && !tag.ContainsKey("autoAimAssistPorts") && (int)tag["autoAimAssistOffPorts"] == 0b0101,
    "R21-G the save holds only the ports still OFF (P1, P3): P2 and P4 stay ON; no target, marker or hold in progress");
var nextGame = new Player(); nextGame.GetModPlayer<AutoAimAssistPlayer>().LoadData(tag);
NewWorld(nextGame);
Check(Mode(1) && Mode(3) && !Mode(0) && !Mode(2), "R21-G the next game (the saved character loaded): P2 and P4 still in the mode");
// autoaim-self (was "their markers arm and mark by themselves"): the mode is restored, the aim is not. Every port starts OFF and
// silent; nothing is marked until that port's own tap.
for (int i = 0; i < 5; i++) Tick();
Check(ports.All(p => !p.Enabled && p.Target == -1) && NativeAutoAim.Targets.All(t => !t.Enabled) && Hints().Count == 0,
    "autoaim-self R21-G the next game: P2 and P4 in the mode, but no marker arms or marks by itself, and no notice");
HoldPad(p2Slot, 1); ReleasePads();
Check(ports[1].Enabled && ports[1].Target == 0 && ports.Where((p, port) => port != 1).All(p => !p.Enabled),
    "autoaim-self R21-G P2's tap marks for P2 only (in its mode)");
NewWorld(new Player());
for (int i = 0; i < 5; i++) Tick();
Check(Enumerable.Range(0, 4).All(Mode) && ports.All(p => !p.Enabled && p.Target == -1) && NativeAutoAim.Targets.All(t => !t.Enabled),
    "autoaim-self R21-G another character (no such save): the mode starts ON, the aim starts OFF (P2's ON did not carry into the new world)");
var noMode = new Terraria.ModLoader.IO.TagCompound(); new Player().GetModPlayer<AutoAimAssistPlayer>().SaveData(noMode);
Check(noMode.Count == 0, "R21-G every port ON (a new character): nothing is written");
var allOff = new Player(); allOff.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistOffPorts"] = 0xF });
var allOffTag = new Terraria.ModLoader.IO.TagCompound(); allOff.GetModPlayer<AutoAimAssistPlayer>().SaveData(allOffTag);
Check(allOffTag.Count == 1 && (int)allOffTag["autoAimAssistOffPorts"] == 0xF, "R21-G every port explicitly OFF is written, so the next load is not the default ON");
var wide = new Player(); wide.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistPorts"] = 0xFF });
var wideTag = new Terraria.ModLoader.IO.TagCompound(); wide.GetModPlayer<AutoAimAssistPlayer>().SaveData(wideTag);
Check(wideTag.Count == 0, "R21-G a corrupt legacy value keeps only the four port bits (0xFF is all ON) and all ON writes nothing");
var legacy = new Player(); legacy.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound { ["autoAimAssistPorts"] = 0b1010 });
Main.LocalPlayer = legacy;
Check(Mode(1) && Mode(3) && !Mode(0) && !Mode(2), "R21-G a legacy save (the old ON bits, key present) keeps that meaning: P2 and P4 ON");
var never = new Player(); never.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound());
Main.LocalPlayer = never;
Check(Enumerable.Range(0, 4).All(Mode), "R21-G a save with the key missing (never chose) is ON for every port");
// R21-H R29: a CPU port never toggles, marks or aims, even with the mode saved for its port.
var cpuWorld = R21Setup();
cpuWorld.Cpu[p2Slot] = true; Tick();
HoldPad(p2Slot, 60); ReleasePads();
Check(!Mode(1) && !ports[1].Enabled && !NativeAutoAim.Targets[p2Slot].Enabled && Hints().Count == 0, "R21-H a CPU port: the hold toggles nothing (R29)");
AutoAimAssistPlayer.Toggle(1, out _); for (int i = 0; i < 3; i++) Tick();
Check(Mode(1) && !ports[1].Enabled && !NativeAutoAim.Targets[p2Slot].Enabled && Rings() == 3, "R21-H with the mode saved for its port, a CPU still never marks or aims");
// R21-I without a real local character (an ephemeral identity) the hold changes and saves nothing.
R21Setup();
var noStore = Locks();
LocalParticipantRegistry.LocalIsEphemeral = true; HoldPad(p1Slot, 60); ReleasePads();
Check(Hints().Count == 0 && Locks().SequenceEqual(noStore), "R21-I no character to keep it: no toggle, no hint, no tap");
LocalParticipantRegistry.LocalIsEphemeral = false;
Check(!Mode(0), "R21-I nothing was saved");
// R21-J a new fighter (session reset) keeps the mode. autoaim-self (was "re-arms its marker, even one switched off by Down"): a marker
// switched off by Down stays OFF through every reset (a new fighter or respawn/resync, a KO, a closed world); one left ON stays ON.
var resetWorld = R21Setup();
HoldPad(p1Slot, 60); ReleasePads(); HoldPad(p1Slot, 1); ReleasePads();
Check(Mode(0) && !ports[0].Enabled, "R21-J setup: P1 in the mode, switched off by Down");
QuietHints();
resetWorld.Spawns++; Tick(); Tick();
Check(Mode(0) && !ports[0].Enabled && !NativeAutoAim.Targets[p1Slot].Enabled && ports.Skip(1).All(p => !p.Enabled),
    "autoaim-self R21-J the reset keeps P1's Down OFF OFF (nothing marked by itself); the normal ports reset OFF");
var notices = Hints();
Check(notices.Count == 3 && notices.All(h => h.Text.EndsWith(" Auto Aim OFF")) && !notices.Any(h => h.Text.StartsWith("P1 ")),
    "autoaim-self R21-J the three normal locks the reset ended each show 'Pn Auto Aim OFF'; P1 (already OFF) shows nothing");
// The fighter missing for a while (a KO), the fighter kind changing, a paused (original-mode) world: none turns an OFF aim on.
QuietHints();
resetWorld.State.Exists = 0; for (int slot = 1; slot < 4; slot++) resetWorld.OtherStates[slot].Exists = 0; for (int i = 0; i < 30; i++) Tick();
resetWorld.State.Exists = 1; for (int slot = 1; slot < 4; slot++) resetWorld.OtherStates[slot].Exists = 1; Tick(); Tick();
resetWorld.State.CharKind = 9; for (int slot = 1; slot < 4; slot++) resetWorld.OtherStates[slot].CharKind = 9; Tick(); Tick();
MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = true; for (int i = 0; i < 10; i++) Tick();
MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = false; Tick(); Tick();
Check(ports.All(p => !p.Enabled) && NativeAutoAim.Targets.All(t => !t.Enabled) && Hints().Count == 0,
    "autoaim-self R21-J a KO (fighter gone 30 updates), a new fighter kind and a paused world leave every OFF aim OFF and silent");
// P1 switched ON in the mode stays ON through the same resets: no OFF/ON notice, it re-arms and marks.
HoldPad(p1Slot, 1); ReleasePads();
Check(ports[0].Enabled && ports[0].Target == 0, "autoaim-self R21-J setup: P1's tap switches its aim ON");
QuietHints();
resetWorld.Spawns++; Tick();
resetWorld.OtherStates[p1Slot].Exists = 0; for (int i = 0; i < 30; i++) Tick(); resetWorld.OtherStates[p1Slot].Exists = 1; Tick();
MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = true; for (int i = 0; i < 10; i++) Tick();
MeleeTerraria.Common.Modes.MatchEnvironmentSystem.TimeFrozen = false; Tick();
Check(ports[0].Enabled && ports[0].Target == 0 && NativeAutoAim.Targets[p1Slot].Enabled && Hints().Count == 0,
    "autoaim-self R21-J P1's ON (in the mode) survives a new fighter, a KO and a paused world: still marking, no notice");
resetWorld.State.CharKind = 8; for (int slot = 1; slot < 4; slot++) resetWorld.OtherStates[slot].CharKind = 8; Tick();
// R21-J2 (review L3) through Prepare: in the mode, a tap switches it off; hold to leave; hold to re-enter: armed and marking at once.
R21Setup();
HoldPad(p1Slot, 60); ReleasePads(); HoldPad(p1Slot, 1); ReleasePads();
Check(Mode(0) && !ports[0].Enabled, "R21-J2 setup: P1 in the mode, switched off by a tap");
HoldPad(p1Slot, 60); ReleasePads();
Check(!Mode(0) && !ports[0].Enabled, "R21-J2 hold: out of the mode, still OFF");
HoldPad(p1Slot, 60);
Check(Mode(0) && ports[0].Enabled && ports[0].Target == 0 && Rings() == 4, "R21-J2 hold again: back in the mode, armed and marking on the toggle update");
ReleasePads();
// R21-K (review L1) a real pause: single-player focus loss / auto-pause and the F8 cursor stop Prepare while the clock and UpdateUI still run (Paused).
// The first Prepare after such a pause (one whole tick or more, however short: autoaim-self, Sol's Medium) cancels every press in progress (as a gated
// sample does); ANS R3b below: a mere hitch does not.
R21Setup();
var frozen = Locks();
HoldPad(p4Slot, 30); Paused(235); Clear(); Tick();
Check(!Mode(3) && Locks().SequenceEqual(frozen), "R21-K pressed, released during a pause: no tap on resume (RV1)");
HoldPad(p4Slot, 30); Paused(235); HoldPad(p4Slot, 40); ReleasePads();
Check(!Mode(3) && Locks().SequenceEqual(frozen), "R21-K a hold across a pause neither toggles nor taps (RV2)");
HoldPad(p4Slot, 1); ReleasePads();
Check(!ports[3].Enabled && !Mode(3), "R21-K after the cancelled presses, a clean tap works (P4's visible ring released)");
HoldPad(p4Slot, 1); ReleasePads();
// autoaim-self (Sol review, the one Medium): the pause menu opened and closed QUICKLY (250 ms or less) used to keep a press that began before it.
// Down pressed, the pause menu (CanPauseGame) up for a few ticks, Down released while it was open, the game back: that was a tap on return, which
// switched the aim on or off with no press made after the pause. Now ONE whole tick without Prepare is a pause, however short, at every length.
var beforePauses = Locks();
foreach (var (ms, ticks) in new (long, int)[] { (0, 1), (16, 1), (100, 6), (200, 12), (234, 1), (250, 15) })
{
    HoldPad(p4Slot, 10); Paused(ms, ticks); Clear(); Tick();
    Check(!Mode(3) && Locks().SequenceEqual(beforePauses) && Main.Chat.Count == 0,
        $"autoaim-self a Down pressed, a {ticks}-tick pause of {ms} ms with the release inside it: no tap on return, no Auto Aim change");
}
HoldPad(p4Slot, 1); ReleasePads();
Check(!ports[3].Enabled && !Mode(3), "autoaim-self after the short pauses a clean tap still works (P4's visible ring released)");
HoldPad(p4Slot, 30); Paused(234); HoldPad(p4Slot, 30);
Check(!Mode(3), "autoaim-self a hold across even a one-tick pause neither toggles nor taps: it has to be released and pressed again");
ReleasePads();
MeleeGamepads.Pads[p1Slot].Buttons = GamepadButtons.DPadRight; Paused(235); Tick();
Check(ports[0].Target == 0, "R21-K a direction first seen held after a pause is not trusted (as after any gate)");
ReleasePads(); MeleeGamepads.Pads[p1Slot].Buttons = GamepadButtons.DPadRight; Tick(); ReleasePads();
Check(ports[0].Target == 1, "R21-K released and pressed again: it cycles");
// ANS row 83: only the assist port succeeds when the same on-screen lock becomes invulnerable.
R21Setup(); HoldPad(p1Slot, 60); ReleasePads();
Main.npc[0].dontTakeDamage = true; Collision.Blocked.Add(1200); Main.GameUpdateCount++; Tick();
Check(ports[0].Target == 2 && NativeAutoAim.Targets[p1Slot].Enabled, "ANS invulnerable target: assist succeeds using obstacle-ranked pool");
Check(Enumerable.Range(1, 3).All(port => ports[port].Target == 0 && !NativeAutoAim.Targets[Array.IndexOf(HudSystem.Map, port)].Enabled), "ANS normal ports retain invulnerable lock without emission");
Main.npc[2].dontTakeDamage = true; Main.npc[1].active = Main.npc[3].active = false; Tick();
Check(ports[0].Enabled && ports[0].Target == 2 && !NativeAutoAim.Targets[p1Slot].Enabled, "ANS no successor: assist keeps armed and never emits at invulnerable lock");
Main.npc[3].active = true; Tick();
Check(ports[0].Target == 3 && NativeAutoAim.Targets[p1Slot].Enabled, "ANS successor arriving later is acquired without another press");
// R21-L (review L2) the hint draws without allocating: the 8 texts and their sizes are made once.
R21Setup();
HoldPad(p1Slot, 60); HoldPad(p2Slot, 60);
var hintLayer = (Terraria.UI.LegacyGameInterfaceLayer)layers[0];
for (int i = 0; i < 5; i++) { Utils.Labels.Clear(); Main.spriteBatch.Lines.Clear(); hintLayer.Draw(); }
long allocated = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 60; i++) { Utils.Labels.Clear(); Main.spriteBatch.Lines.Clear(); hintLayer.Draw(); }
allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
Console.WriteLine($"R21-L 60 drawn frames with two hints and four lock-ons: {allocated} bytes allocated");
Check(allocated == 0 && Utils.Labels.Count == 2, "R21-L drawing the hints allocates nothing after warm-up");
// autoaim-self: the aim's own eight texts ("P1 Auto Aim ON" ... "P4 Auto Aim OFF") are made and measured once with them.
Check(Terraria.GameContent.FontAssets.MouseText.Value.Measures == 16, "R21-L the sixteen hint texts (mode and aim) are measured once");
Check(Utils.LastLabelOrigin.X == "P2 Auto Aim Assist Mode ON".Length * 10f / 2 && Utils.LastLabelOrigin.Y == 0, "R21-L each hint is centred under the feet");
ReleasePads();
// ---------------------------------------------------------------- R21 turn wire (MTB v2.45 mtb_set_article_turn) through Prepare
// The flag is sent before every step: 1 for a human slot with "Turn Toward Target When Firing" on while its assist mode and aim are active, 0 for CPU
// slots and with the option off. A target behind is aimed at only with the option on, the v2.45 export present and the fighter in a
// special action (motion id >= 341); otherwise the front rule of before. An absent export is inert and keeps the front rule.
var turnConfig = Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.Common.Combat.HitBridgeConfig>();
void Act(EngineSession world, int action) { world.State.ActionState = action; for (int slot = 1; slot < 4; slot++) world.OtherStates[slot].ActionState = action; }
float Behind = (808 - 1000) / 3.5f; // NPC 0 moved to x 800: centre 808, behind fighters facing right at x 1000
var turnWorld = R21Setup(); // every port on NPC 0, in front
Check(NativeAutoAim.Targets.All(t => t.Enabled) && NativeArticleTurn.On.All(t => !t), "ANS normal aim never sends turn even with a front target");
Main.npc[0].position = new(800, 800); Act(turnWorld, 350); Tick();
Check(NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.On.All(t => !t), "ANS normal aim never emits backwards in a special");
HoldPad(p1Slot, 60); ReleasePads();
Check(NativeArticleTurn.On[p1Slot] && Enumerable.Range(0, 4).Where(slot => slot != p1Slot).All(slot => !NativeArticleTurn.On[slot] && !NativeAutoAim.Targets[slot].Enabled), "ANS only the assist port turns and emits backwards");
for (int slot = 0; slot < 4; slot++) if (slot != p1Slot) { HoldPad(slot, 60); ReleasePads(); }
Main.npc[0].position = new(1100, 800); Act(turnWorld, 0); Tick();
Check(NativeAutoAim.Targets.All(t => t.Enabled) && NativeArticleTurn.On.All(t => t), "R21-M option on (default), aim active on human slots: turn 1 for all four");
Main.npc[0].position = new(800, 800); Tick();
Check(ports.All(p => p.Target == 0) && NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.On.All(t => !t),
    "R21-M target behind in a normal action (walking, an item throw): front rule, no aim, turn 0");
Act(turnWorld, 350); Tick();
Check(NativeAutoAim.Targets.All(t => t.Enabled && t.X == Behind) && NativeArticleTurn.On.All(t => t),
    "R21-M target behind in a special (>= 341): aimed behind and turn 1, so the engine turns before firing");
Act(turnWorld, 340); Tick();
Check(NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.On.All(t => !t), "R21-M motion 340 (the last common action): front rule again");
Act(turnWorld, 350);
turnConfig.TurnTowardTargetWhenFiring = false; Tick();
Check(NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.On.All(t => !t), "R21-M option off: turn 0 on every slot and the front rule, even in a special");
Main.npc[0].position = new(1100, 800); Tick();
Check(NativeAutoAim.Targets.All(t => t.Enabled) && NativeArticleTurn.On.All(t => !t), "R21-M option off, target in front: aimed as before, turn 0");
turnConfig.TurnTowardTargetWhenFiring = true; Main.npc[0].position = new(800, 800); Tick();
Check(NativeArticleTurn.On.All(t => t), "R21-M option back on, target behind, special: turn 1 on every human slot");
turnWorld.Cpu[p2Slot] = true; Tick();
Check(!NativeArticleTurn.On[p2Slot] && !NativeAutoAim.Targets[p2Slot].Enabled
    && Enumerable.Range(0, 4).Where(slot => slot != p2Slot).All(slot => NativeArticleTurn.On[slot] && NativeAutoAim.Targets[slot].X == Behind),
    "R21-M R29: a CPU slot gets 0 (the engine has no human mask); the human slots keep 1");
turnWorld.Cpu[p2Slot] = false;
// A creation clears the flag in the engine; it is sent again before the next step.
var resendWorld = R21Setup(); Act(resendWorld, 350);
HoldPad(p1Slot, 60); ReleasePads(); // P1 in Auto Aim Assist Mode
Array.Fill(NativeArticleTurn.On, false); Tick();
Check(NativeArticleTurn.On[p1Slot] && NativeArticleTurn.On.Count(t => t) == 1, "R21-M a flag cleared in the engine (every creation clears it) is sent again before the next step");
Array.Fill(NativeArticleTurn.On, false); resendWorld.Spawns++; Tick();
Check(NativeArticleTurn.On[p1Slot] && Enumerable.Range(0, 4).Where(slot => slot != p1Slot).All(slot => !NativeArticleTurn.On[slot]),
    "R21-M a new fighter: P1's mode re-arms and its flag is sent in that same update; the normal ports have no lock (turn 0)");
for (int slot = 0; slot < 4; slot++) if (slot != p1Slot) MeleeGamepads.Pads[slot].Buttons = GamepadButtons.DPadDown;
Tick(); Clear(); Tick();
Check(NativeArticleTurn.On[p1Slot] && NativeArticleTurn.On.Count(t => t) == 1, "R21-M the other ports normal marks never enable turn");
int sentBefore = NativeArticleTurn.Sent; Tick(); Tick();
Check(NativeArticleTurn.Sent - sentBefore == 8, "R21-M sent for every slot before every step (4 per update)");
Main.npc[0].position = new(2100, 800); Main.npc[1].active = Main.npc[2].active = Main.npc[3].active = false; Tick();
Check(NativeArticleTurn.On.All(t => !t) && NativeAutoAim.Targets.All(t => !t.Enabled), "R21-M a remembered off-screen lock: no aim, turn 0");
// DLL older than v2.45: the export is absent; nothing is relaxed and nothing reaches the engine.
var oldWorld = R21Setup(); Main.npc[0].position = new(800, 800); Act(oldWorld, 350);
HoldPad(p1Slot, 60); ReleasePads();
NativeArticleTurn.Available = false; Array.Fill(NativeArticleTurn.On, false); sentBefore = NativeArticleTurn.Sent; Tick(); Tick();
Check(NativeAutoAim.Targets.All(t => !t.Enabled) && NativeArticleTurn.Sent == sentBefore && NativeArticleTurn.On.All(t => !t),
    "R21-M absent export (DLL < v2.45): inert, and the target behind is not aimed at (a laser would fly backwards unturned)");
NativeArticleTurn.Available = true;
// ---------------------------------------------------------------- ANS R3: a toggle writes nothing to the chat. The feet hint still shows it.
// AnnounceMode logs "P<n> Auto Aim Assist Mode: ON|OFF" (the en-US hjson, {0} is the port). The chat stays empty: a hold that
// flips the mode, a longer hold, a release, a tap, a CPU port, a refused toggle and a cancelled hold. Prepare alone is what
// these checks run: no Draw is called. The feet hint keeps the plain lock-on tint and has no colon.
// R3-A one second held flips P2 once and the chat stays empty; holding longer repeats nothing; the release writes nothing.
R21Setup(); Main.Chat.Clear();
HoldPad(p2Slot, 59);
Check(!Mode(1) && Main.Chat.Count == 0, "R3-A 59 held updates: not toggled, nothing in the chat");
Tick();
Check(Mode(1) && Main.Chat.Count == 0, "R3-A the 60th held update flips P2's mode and writes nothing to the chat");
hint = Hints();
Check(hint.Count == 1 && hint[0].Text == "P2 Auto Aim Assist Mode ON" && Same(hint[0].Color, tintOf[1]) && Main.Chat.Count == 0, "R3-A the feet hint stays as it was (no colon) and the chat stays empty");
HoldPad(p2Slot, 120);
Check(Mode(1) && Main.Chat.Count == 0, "R3-A holding three seconds in all does not toggle again and writes nothing");
ReleasePads();
Check(Mode(1) && Main.Chat.Count == 0, "R3-A the release after a hold writes nothing");
// R3-B the next hold is OFF, still with an empty chat.
HoldPad(p2Slot, 60); ReleasePads();
Check(!Mode(1) && Main.Chat.Count == 0, "R3-B the next hold turns P2 OFF and writes nothing to the chat");
// R3-C each port flips (HudSystem.Map {2,0,3,1}: a slot number would toggle the wrong port). The chat stays empty.
R21Setup(); Main.Chat.Clear();
for (int port = 0; port < 4; port++) { HoldPad(SlotOfPort(port), 60); ReleasePads(); }
Check(Main.Chat.Count == 0 && Enumerable.Range(0, 4).All(Mode), "R3-C P1-P4 ON: each port's mode flips, and the chat stays empty");
for (int port = 3; port >= 0; port--) { HoldPad(SlotOfPort(port), 60); ReleasePads(); }
Check(Main.Chat.Count == 0 && Enumerable.Range(0, 4).All(port => !Mode(port)), "R3-C P4-P1 OFF: each port's mode flips back, and the chat stays empty");
// R3-D a tap (a release before one second) is no toggle: nothing.
R21Setup(); Main.Chat.Clear();
HoldPad(p1Slot, 59); ReleasePads(); HoldPad(p1Slot, 1); ReleasePads();
Check(Main.Chat.Count == 0 && !Mode(0), "R3-D a 59-update press and a 1-update tap: no toggle, nothing in the chat");
// R3-E a CPU port never toggles (R29): nothing; a human port beside it still flips, still with an empty chat.
var cpuChat = R21Setup(); cpuChat.Cpu[p2Slot] = true; Tick(); Main.Chat.Clear();
HoldPad(p2Slot, 60); ReleasePads();
Check(Main.Chat.Count == 0 && !Mode(1), "R3-E a CPU port: the hold toggles nothing and writes nothing");
HoldPad(p1Slot, 60); ReleasePads();
Check(Mode(0) && Main.Chat.Count == 0, "R3-E the human P1 beside the CPU flips its mode and writes nothing to the chat");
// R3-F Toggle returned false (an ephemeral identity: no character to keep the mode): nothing.
R21Setup(); Main.Chat.Clear();
LocalParticipantRegistry.LocalIsEphemeral = true; HoldPad(p1Slot, 60); ReleasePads(); LocalParticipantRegistry.LocalIsEphemeral = false;
Check(Main.Chat.Count == 0 && !Mode(0), "R3-F no character to keep the mode (Toggle false): nothing in the chat");
HoldPad(p1Slot, 60); ReleasePads();
Check(Mode(0) && Main.Chat.Count == 0, "R3-F with the character back the same hold flips the mode and writes nothing");
// R3-G a hold cancelled by a gate (focus, cached unfocused poll, disconnect, CSS lock, cursor) toggles nothing and writes nothing; a clean hold after it flips once.
foreach (var gate in gatesR21)
foreach (bool releasedInGate in new[] { false, true })
{
    R21Setup(); Main.Chat.Clear();
    HoldPad(p4Slot, 30); gate.Set(true); Tick();
    if (releasedInGate) { Clear(); Tick(); gate.Set(false); Tick(); }
    else { gate.Set(false); HoldPad(p4Slot, 40); ReleasePads(); }
    Check(!Mode(3) && Main.Chat.Count == 0, $"R3-G {gate.Name} mid-hold (released {(releasedInGate ? "in" : "after")} it): nothing toggled, nothing in the chat");
    HoldPad(p4Slot, 60); ReleasePads();
    Check(Mode(3) && Main.Chat.Count == 0, $"R3-G {gate.Name}: a clean hold afterwards flips P4 once and writes nothing");
}
R21Setup(); Main.Chat.Clear();
Main.drawingPlayerChat = true; Main.keyState = new(Keys.O); for (int i = 0; i < 90; i++) Tick(); ReleasePads(); Main.drawingPlayerChat = false;
Check(!Mode(HudSystem.PortOf(0)) && Main.Chat.Count == 0, "R3-G holding O while typing in the chat toggles nothing and writes nothing");
// R3-H the keyboard O is the local player's port. The interface hidden and the marker hidden by config change nothing, and the chat stays empty.
R21Setup(); Main.Chat.Clear();
Main.hideUI = true; markerConfig.ShowAutoAimMarker = false;
Main.keyState = new(Keys.O); for (int i = 0; i < 60; i++) Tick(); ReleasePads();
Main.hideUI = false; markerConfig.ShowAutoAimMarker = true;
Check(Mode(HudSystem.PortOf(0)) && Main.Chat.Count == 0, "R3-H O held one second: the local port flips, with the interface and the marker hidden, and the chat stays empty");
// R3-I two ports toggling in the same update: both flip, nothing in the chat.
R21Setup(); Main.Chat.Clear();
MeleeGamepads.Pads[p1Slot].Buttons = MeleeGamepads.Pads[p4Slot].Buttons = GamepadButtons.DPadDown; for (int i = 0; i < 60; i++) Tick(); ReleasePads();
Check(Mode(0) && Mode(3) && !Mode(1) && !Mode(2) && Main.Chat.Count == 0, "R3-I P1 and P4 held together: both flip, and the chat stays empty");
// R3-J a mode only restored (the saved character loaded in the next game, a new fighter) is not a toggle: silent.
var chatCharacter = new Player();
R21Setup(chatCharacter);
HoldPad(p2Slot, 60); ReleasePads(); HoldPad(p4Slot, 60); ReleasePads();
var chatTag = new Terraria.ModLoader.IO.TagCompound(); chatCharacter.GetModPlayer<AutoAimAssistPlayer>().SaveData(chatTag);
var chatNext = new Player(); chatNext.GetModPlayer<AutoAimAssistPlayer>().LoadData(chatTag);
Main.Chat.Clear();
NewWorld(chatNext); for (int i = 0; i < 5; i++) Tick();
Check(Mode(1) && Mode(3) && !Mode(0) && !Mode(2) && Main.Chat.Count == 0, "R3-J the next game restores P2 and P4 in the mode (P1 and P3 stay OFF) without a chat line");
EngineDriver.Session.Spawns++; for (int i = 0; i < 3; i++) Tick();
Check(Mode(1) && Mode(3) && !Mode(0) && !Mode(2) && Main.Chat.Count == 0, "R3-J a new fighter (session reset) keeps the modes without a chat line");
// R3-L the toggle writes nothing to the chat. The feet hint of the same toggle keeps the plain lock-on tint.
for (int port = 0; port < 4; port++)
{
    R21Setup(); Main.Chat.Clear();
    HoldPad(SlotOfPort(port), 60);
    hint = Hints();
    Check(Mode(port) && Main.Chat.Count == 0, $"R3-L P{port + 1}: the hold flips the mode and the chat stays empty");
    Check(hint.Count == 1 && hint[0].Text == $"P{port + 1} Auto Aim Assist Mode ON" && Same(hint[0].Color, tintOf[port]),
        $"R3-L P{port + 1}: the feet hint of the same toggle keeps the plain lock-on tint");
    ReleasePads();
    Check(Mode(port) && Main.Chat.Count == 0, $"R3-L P{port + 1}: the release writes nothing");
}
// R3-K the log text is the mod's en-US hjson (not the code's fallback): both keys exist there with the {0} port placeholder.
// autoaim-self: four texts now, the mode's two and the aim's two (AimOn / AimOff), all from the hjson.
Check(Terraria.ModLoader.Mod.Texts.Count == 4 && Terraria.ModLoader.Mod.Texts.All(t => t.FromHjson), "R3-K the four log texts are keys of the mod's en-US hjson");
Check(Terraria.ModLoader.Mod.Texts.Any(t => t.Key == "Mods.MeleeTerraria.AutoAimAssist.ModeOn" && t.Value == "P{0} Auto Aim Assist Mode: ON")
    && Terraria.ModLoader.Mod.Texts.Any(t => t.Key == "Mods.MeleeTerraria.AutoAimAssist.ModeOff" && t.Value == "P{0} Auto Aim Assist Mode: OFF"), "R3-K the hjson values: 'P{0} Auto Aim Assist Mode: ON' and ': OFF'");
Check(Terraria.ModLoader.Mod.Texts.Any(t => t.Key == "Mods.MeleeTerraria.AutoAimAssist.AimOn" && t.Value == "P{0} Auto Aim: ON")
    && Terraria.ModLoader.Mod.Texts.Any(t => t.Key == "Mods.MeleeTerraria.AutoAimAssist.AimOff" && t.Value == "P{0} Auto Aim: OFF"), "autoaim-self R3-K the hjson values: 'P{0} Auto Aim: ON' and ': OFF'");
// ---------------------------------------------------------------- ANS R3b: a frame hitch during the hold pauses it; it never cancels it
// A hitch (autosave, GC, a screenshot) is only the clock moving while every tick still runs, late (Hitch); a real host pause (R21-K) is whole ticks of UpdateUI
// without Prepare (Paused). The hold counts held updates, so a hitch is one update of the second, whatever its length: the gap pauses the timer. A real release
// still ends the hold, a short press stays a tap, a direction pressed during the hitch is a real press, and a pause cancels as before (R21-K above).
foreach (long ms in new long[] { 150, 251, 400, 1500, 20000 })
{
    R21Setup(); Main.Chat.Clear();
    HoldPad(p4Slot, 30); Hitch(ms); HoldPad(p4Slot, 29);
    Check(!Mode(3) && Main.Chat.Count == 0, $"R3b {ms} ms hitch inside a hold: 59 held updates, not toggled yet");
    HoldPad(p4Slot, 1);
    Check(Mode(3) && Main.Chat.Count == 0, $"R3b {ms} ms hitch inside a hold: the 60th held update toggles P4's mode once and writes nothing");
    HoldPad(p4Slot, 90); ReleasePads();
    Check(Mode(3) && Main.Chat.Count == 0, $"R3b {ms} ms hitch: holding on, then the release, toggles nothing more");
}
R21Setup(); Main.Chat.Clear();
Hitch(300); HoldPad(p4Slot, 1); Hitch(700); HoldPad(p4Slot, 28); Hitch(2000); HoldPad(p4Slot, 31);
Check(Mode(3) && Main.Chat.Count == 0, "R3b three hitches (300, 700, 2000 ms) in one hold: 60 held updates in all toggle once and write nothing");
ReleasePads();
// A real release is still the end of the hold: with a hitch before it, after it, or inside it.
R21Setup(); Main.Chat.Clear();
HoldPad(p4Slot, 40); ReleasePads(); Hitch(500); HoldPad(p4Slot, 40); ReleasePads();
Check(!Mode(3) && Main.Chat.Count == 0, "R3b 40 updates, a real release, a hitch, 40 more: two presses, no toggle");
HoldPad(p4Slot, 30); Hitch(500); ReleasePads(); HoldPad(p4Slot, 30); ReleasePads();
Check(!Mode(3) && Main.Chat.Count == 0, "R3b 30 updates, a hitch with the release inside it, 30 more: two presses, no toggle");
// A short press with a hitch is still a tap (the ring the tap releases), never a hold.
R21Setup(); Main.Chat.Clear();
Check(ports[3].Enabled, "R3b setup: P4's ring is on");
HoldPad(p4Slot, 10); Hitch(5000); HoldPad(p4Slot, 10); ReleasePads();
Check(!Mode(3) && !ports[3].Enabled && Main.Chat.Count == 0, "R3b a 20-update press with a 5 s hitch is one tap (the visible ring released), not a hold");
// A direction pressed during the hitch is a real press: it cycles (after a pause it is not trusted, R21-K).
R21Setup();
MeleeGamepads.Pads[p1Slot].Buttons = GamepadButtons.DPadRight; Hitch(500); Tick();
Check(ports[0].Target == 1, "R3b a direction first seen held after a hitch cycles (the game kept running)");
ReleasePads();
// A pause still cancels, also for a hold that began before it and is still held after it, and now also a brief one (autoaim-self).
R21Setup(); Main.Chat.Clear();
HoldPad(p4Slot, 30); Paused(400, 25); HoldPad(p4Slot, 40); ReleasePads();
Check(!Mode(3) && Main.Chat.Count == 0, "R3b a hold across a real pause (25 ticks without Prepare, 400 ms) neither toggles nor writes");
HoldPad(p4Slot, 30); Paused(48, 3); HoldPad(p4Slot, 30);
Check(!Mode(3) && Main.Chat.Count == 0, "R3b a brief pause (3 ticks, 64 ms in all) is a pause too (autoaim-self): the hold across it neither toggles nor writes");
ReleasePads();
// A hitch right after a pause ended (resume, then a late tick) behaves as a hitch.
R21Setup(); Main.Chat.Clear();
HoldPad(p4Slot, 30); Paused(400, 25); ReleasePads(); Tick();
HoldPad(p4Slot, 20); Hitch(800); HoldPad(p4Slot, 40); ReleasePads();
Check(Mode(3) && Main.Chat.Count == 0, "R3b after a pause is over, a new hold with a hitch in it toggles once and writes nothing");
ReleasePads();
// ---------------------------------------------------------------- autoaim-self: Auto Aim never turns itself on; every change shows a notice
// User 2026-10-22: "el auto aim se sigue activando solo sin presionar el d pad abajo", and on every change the same kind of notice as the
// mode's. Only a port's own tap (or the hold entering the mode) turns its aim ON; a restored mode, a new world, a reset, a KO or another
// controller never do. AutoAimSystem.NoteAim: "Pn Auto Aim ON|OFF" under the feet in the port's tint (below the mode's line when both
// show), plus the client.log line "[autoaim] Pn Auto Aim: ON|OFF"; the chat stays quiet (g70).
var aimLog = Terraria.ModLoader.ModContent.GetInstance<MeleeTerraria.MeleeTerraria>().Logger.Infos;
// S1 a new character (every mode ON, g46) entering a world with four enemies on screen: nothing marks by itself, nothing is announced.
var s1 = new Player(); R21Setup(s1); s1.GetModPlayer<AutoAimAssistPlayer>().LoadData(new Terraria.ModLoader.IO.TagCompound());
NewWorld(s1); aimLog.Clear(); Main.Chat.Clear();
for (int i = 0; i < 120; i++) Tick();
Check(Enumerable.Range(0, 4).All(Mode) && ports.All(p => !p.Enabled && p.Target == -1) && NativeAutoAim.Targets.All(t => !t.Enabled)
    && Rings() == 0 && Hints().Count == 0 && aimLog.Count == 0,
    "autoaim-self S1 world entry with every mode ON and four enemies on screen, 2 s: no port aims or marks by itself, no notice, no log");
// S2 P1's tap: ON, with its notice under P1's feet in P1's red; one log line; nothing in the chat.
HoldPad(p1Slot, 1); ReleasePads();
var aimHints = Hints();
Check(ports[0].Enabled && ports[0].Target == 0 && NativeAutoAim.Targets[p1Slot].Enabled && ports.Skip(1).All(p => !p.Enabled),
    "autoaim-self S2 P1's tap turns P1's aim ON (its mode marks the enemy); the other ports stay OFF");
Check(aimHints.Count == 1 && aimHints[0].Text == "P1 Auto Aim ON" && Same(aimHints[0].Color, tintOf[0])
    && aimHints[0].Position.X == 1000 && aimHints[0].Position.Y == 1010 && Main.Chat.Count == 0,
    "autoaim-self S2 notice 'P1 Auto Aim ON' under P1's feet in P1's lock-on red, like the mode's; nothing in the chat");
for (int i = 0; i < 89; i++) Tick();   // set on the release's update: that one and 89 more are the 90
Check(Hints().Count == 1, "autoaim-self S2 the notice lasts 90 updates (1.5 s), like the mode's");
Tick(); Check(Hints().Count == 0, "autoaim-self S2 then it goes");
// S3 in the mode, everything dead: P1 searches (still ON, silent). A tap with nothing to mark switches it OFF (notice); then an enemy
// coming on screen is NOT marked by itself.
for (int i = 0; i < 4; i++) Main.npc[i].life = 0;
Tick();
Check(ports[0].Enabled && ports[0].Target == -1 && Hints().Count == 0, "autoaim-self S3 setup: everything dead, P1 searching in its mode (still ON, no notice)");
HoldPad(p1Slot, 1); ReleasePads();
aimHints = Hints();
Check(!ports[0].Enabled && aimHints.Count == 1 && aimHints[0].Text == "P1 Auto Aim OFF",
    "autoaim-self S3 a tap while P1 searches with nothing to mark switches it OFF, with 'P1 Auto Aim OFF'");
QuietHints();
Main.npc[5] = new NPC { whoAmI = 5, active = true, type = 1, position = new(1300, 800) };
for (int i = 0; i < 30; i++) Tick();
Check(!ports[0].Enabled && !NativeAutoAim.Targets[p1Slot].Enabled && Hints().Count == 0,
    "autoaim-self S3 an enemy coming on screen afterwards is not marked: P1 stays OFF, silent");
// S4 outside the mode the aim switching itself off is announced too.
HoldPad(p2Slot, 60); ReleasePads();
aimHints = Hints();
Check(!Mode(1) && aimHints.Count == 1 && aimHints[0].Text == "P2 Auto Aim Assist Mode OFF",
    "autoaim-self S4 setup: P2 leaves its mode (P2's aim was OFF, so only the mode's notice)");
HoldPad(p2Slot, 1); ReleasePads(); QuietHints();
Check(ports[1].Enabled && ports[1].Target == 5, "autoaim-self S4 setup: P2's tap marks the enemy");
Main.npc[5].life = 0; Tick();
aimHints = Hints();
Check(!ports[1].Enabled && aimHints.Count == 1 && aimHints[0].Text == "P2 Auto Aim OFF" && Same(aimHints[0].Color, tintOf[1]),
    "autoaim-self S4 outside the mode, its enemy dead and nobody else on screen: 'P2 Auto Aim OFF' with no press");
// S5 the hold entering the mode arms P2's aim (a Down press of P2's own): both notices, the aim's on the line below the mode's.
QuietHints();
HoldPad(p2Slot, 60);
aimHints = Hints();
Check(Mode(1) && ports[1].Enabled && aimHints.Count == 2 && aimHints[0].Text == "P2 Auto Aim Assist Mode ON" && aimHints[1].Text == "P2 Auto Aim ON"
    && aimHints[1].Position.X == aimHints[0].Position.X && aimHints[1].Position.Y == aimHints[0].Position.Y + 22f * 0.8f,
    "autoaim-self S5 the hold entering the mode arms P2's aim: the mode's notice, and 'P2 Auto Aim ON' on the line below it");
ReleasePads();
// S6 the log has one line per change, in order, from the hjson texts; the chat stayed empty throughout.
Check(aimLog.Where(l => l.Contains(" Auto Aim: ")).SequenceEqual(new[] { "[autoaim] P1 Auto Aim: ON", "[autoaim] P1 Auto Aim: OFF",
        "[autoaim] P2 Auto Aim: ON", "[autoaim] P2 Auto Aim: OFF", "[autoaim] P2 Auto Aim: ON" }) && Main.Chat.Count == 0,
    "autoaim-self S6 client.log: one '[autoaim] Pn Auto Aim: ON|OFF' line per change, in order; the chat stays empty");
// S7 a phantom controller (a Steam Input duplicate, a spare or drifting pad) that no fighter reads: its D-pad down, tapped or held,
// never reaches P1's aim. Slots 2 and 3 are planned CPUs, so pad 3 is nobody's (slot 0, the local fighter, is P3 on pad 0 and stays ON).
var phantomWorld = R21Setup();
for (int slot = 0; slot < 4; slot++) if (slot != p1Slot) phantomWorld.Cpu[slot] = true;
Tick(); HoldPad(p1Slot, 1); ReleasePads(); QuietHints();
Check(!ports[0].Enabled, "autoaim-self S7 setup: P1's own tap switched its aim OFF");
for (int round = 0; round < 5; round++) { HoldPad(3, 10); Clear(); Tick(); }
HoldPad(3, 90); Clear(); for (int i = 0; i < 5; i++) Tick();
Check(!ports[0].Enabled && !Mode(0) && !NativeAutoAim.Targets[p1Slot].Enabled && Hints().Count == 0,
    "autoaim-self S7 a phantom pad's D-pad down (five taps and a long hold) neither turns P1's aim on nor toggles its mode; nothing is announced");
HoldPad(p1Slot, 1); ReleasePads();
Check(ports[0].Enabled && ports[0].Target == 0, "autoaim-self S7 P1's own pad still works");
for (int slot = 0; slot < 4; slot++) phantomWorld.Cpu[slot] = false;
ReleasePads();
Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL; input transition controls");
Console.WriteLine(failures == 0 ? "TEST PASS" : "TEST FAIL");
return failures == 0 ? 0 : 1;
