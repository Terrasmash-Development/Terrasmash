// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Hud;

static class Program
{
 static int total, failed;
 static bool control;   // "control": the whole change set removed (f73ff0c gate, rounds 1-3), every check that guards it must fail
 static bool r2gate;    // "control2": only round 3 removed, i.e. the round 2 gate and ForwardStart; exactly the round 3 checks must fail
 static bool control3;  // "control3": round 3 as first written (typing blocks Start -> pause, but nothing waits for a release); only the release checks must fail
 static string sourceRoot;
 static void Check(bool ok, string name) { total++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }
 static void Press(ModeMenuSession s, string button) {
  s.Step(new MenuInput { Focus = true });
  s.Step(new MenuInput { Focus = true, Down = button == "down", Confirm = button == "a", Cancel = button == "b" });
  s.Step(new MenuInput { Focus = true });
 }
 static int Main(string[] args) {
  control = args.Contains("control");
  r2gate = args.Contains("control2");
  control3 = args.Contains("control3");
  sourceRoot = args.FirstOrDefault(a => a.StartsWith("src="))?.Substring(4);
  Join(); JoinRound2(); JoinRound3(); PauseRelease(); Wiring(); Menus(); Tags();
  Console.WriteLine($"UI TESTS {total-failed}/{total}, failures {failed}, control={control}, control2={r2gate}, control3={control3}");
  return failed == 0 ? 0 : 1;
 }
 static void Join() {
  var g = new ControllerJoinGate();
  bool Step(int mask, int start, bool screen=false, bool allowed=true, bool focus=true) => g.Step(mask,start,screen,allowed && !control,focus);
  Check(!Step(1,0), "initial pad not a new arrival");
  Check(!Step(1,1), "initial pad Start remains pause"); Step(1,0);
  Check(!Step(3,0), "plug alone does not open CSS");
  Check(Step(3,2), "new P2 Start opens CSS");
  Check(!Step(3,2), "held Start cannot reopen");
  Step(3,0,true); Check(!Step(3,2), "joined pad subsequently pauses");
  Step(1,0); Step(3,0); Check(!Step(3,2,false,true,false), "no join unfocused");
  Check(!Step(3,2), "focus return with held button cannot open"); Step(3,0);
  Check(Step(3,2), "fresh focused press after disconnect opens");
  g.Reset(); Step(0,0); Check(Step(4,4), "keyboard-only world first hotplug Start opens");
  g.Reset(); Step(1,0); Step(3,2,false,false); Check(!Step(3,2), "blocked UI cannot leak held Start"); Step(3,0); Check(Step(3,2), "blocked arrival can retry fresh Start");
  JoinSeats();
 }
 // fix-1225-t (O16-H2): the same gate told who plays (each port's controller, and the controllers known to be a player's).
 static void JoinSeats() {
  bool Run(int[] before, int[] after, int players, bool startHeld, bool other=false) {
   var g = new ControllerJoinGate();
   bool S(int mask, int start, int[] seats, int who=0) => g.Step(mask, start, false, !control, true, seats, who);
   S(before[1] >= 0 ? 3 : 1, 0, before); S(before[1] >= 0 ? 3 : 1, 0, before);
   S(1, 0, new[] { 0, -1, -1, -1 });                         // the second controller is gone (or never was)
   bool opened = S(3, startHeld ? 2 : 0, new[] { 0, -1, -1, -1 }, players);   // back: the ports see it one tick later
   opened |= S(3, startHeld ? 2 : 0, after, players); opened |= S(3, 0, after, players);
   return opened | S(3, other ? 3 : 2, after, players);
  }
  int[] none = { 0, -1, -1, -1 }, p2 = { 0, 1, -1, -1 };
  Check(!Run(p2, p2, 0, false), "P2's controller back on its port: its Start pauses");
  Check(!Run(p2, p2, 0, true), "P2's controller back with Start down: no select screen");
  Check(!Run(p2, none, 2, false), "a controller whose slot waits for it is no new one, whatever the ports say");
  Check(Run(none, p2, 0, false) || control, "a new controller that got a port by itself still opens CSS with Start");
  Check(Run(none, none, 0, false) || control, "a new controller without a port opens CSS with Start");
  Check(Run(p2, none, 0, false) || control, "another controller, not on the missing player's port, is a new one");
  Check(!Run(none, p2, 0, false, true), "a player's Start in the same tick wins: the pause");
 }
 // ---- Round 2 (row 8): the two findings of the independent review. -------------------------------------------------------------
 // The gate as it was in f73ff0c, kept only as the negative control: with "control" the same sequences run on it and must fail.
 sealed class LegacyGate {
  int c, p, h; bool s;
  public void Reset() { c = p = h = 0; s = false; }
  public bool Step(int connected, int start, bool screenOpen, bool allowed, bool focused) {
   if (s) p |= connected & ~c; s = true; c = connected; p &= connected;
   int pressed = start & ~h; h = start;
   if (screenOpen) p = 0;
   if (!focused || !allowed || (pressed & p) == 0) return false;
   p = 0; return true;
  }
 }
 static (Func<int,int,bool,bool,bool,bool> Step, Action Reset) NewGate() {
  if (control) { var o = new LegacyGate(); return (o.Step, o.Reset); }
  var n = new ControllerJoinGate(); return ((connected, start, screenOpen, allowed, focused) => n.Step(connected, start, screenOpen, allowed, focused), n.Reset);
 }
 static readonly string[] Names = { "direct", "engineOn", "optionsOpen", "fancyUi", "screenOpen", "inputLocked", "hudVisible", "resultsActive", "flowBusy", "singlePlayer", "dead", "chatOpen", "editingSign", "editingChest", "inputBlocked", "inventoryOpen", "talkingToNpc", "npcChatShown" };
 static readonly string[] Typing = { "chatOpen", "editingSign", "editingChest", "inputBlocked" };
 static readonly string[] Round3 = { "inventoryOpen", "talkingToNpc", "npcChatShown" };
 // The state in which a new pad's Start may open CSS: the four "needs" on, every blocker off. flips inverts the named inputs.
 static bool Allowed(params string[] flips) {
  bool V(string n) => (n is "direct" or "engineOn" or "hudVisible" or "singlePlayer") ^ flips.Contains(n);
  if (control)   // the expression of f73ff0c: no typing flags at all
   return V("direct") && V("engineOn") && !V("optionsOpen") && !V("fancyUi") && !V("screenOpen") && !V("inputLocked") && V("hudVisible")
    && !V("resultsActive") && !V("flowBusy") && V("singlePlayer") && !V("dead");
  return ControllerJoinGate.Allowed(direct: V("direct"), engineOn: V("engineOn"), optionsOpen: V("optionsOpen"), fancyUi: V("fancyUi"),
   screenOpen: V("screenOpen"), inputLocked: V("inputLocked"), hudVisible: V("hudVisible"), resultsActive: V("resultsActive"),
   flowBusy: V("flowBusy"), singlePlayer: V("singlePlayer"), dead: V("dead"),
   chatOpen: V("chatOpen"), editingSign: V("editingSign"), editingChest: V("editingChest"), inputBlocked: V("inputBlocked"),
   // control2: the round 2 expression, i.e. the three round 3 terms never true
   inventoryOpen: !r2gate && V("inventoryOpen"), talkingToNpc: !r2gate && V("talkingToNpc"), npcChatShown: !r2gate && V("npcChatShown"));
 }
 // ForwardStart's condition (Start of a pad becomes the pause menu's MapFull trigger). Before round 3 it was unconditional.
 static bool PauseStart(params string[] flips) {
  if (control || r2gate) return true;
  bool V(string n) => flips.Contains(n);
  return ControllerJoinGate.PauseStartForwarded(chatOpen: V("chatOpen"), editingSign: V("editingSign"), editingChest: V("editingChest"), inputBlocked: V("inputBlocked"));
 }
 static void JoinRound2() {
  // Finding 2. The real reader (MeleeGamepads.Read) hands over NEUTRAL buttons while unfocused, so the unfocused frame carries start=0.
  var (gate, reset) = NewGate();
  bool step(int m, int s, bool screen = false, bool allowed = true, bool focus = true) => gate(m, s, screen, allowed, focus);
  step(1,0,false,true,true); step(3,0,false,true,true);
  Check(!step(3,0,false,true,false), "unfocused (neutral) frame opens nothing");
  Check(!step(3,2,false,true,true), "focus regained with Start already held is not a new press");
  Check(!step(3,2,false,true,true), "the held Start stays no press");
  Check(!step(3,0,false,true,true), "release observed with focus opens nothing by itself");
  Check(step(3,2,false,true,true), "the next focused press after that release opens CSS");
  Check(!step(3,2,false,true,true), "and holding it does not reopen");
  reset(); step(1,0); step(3,0);
  for (int i = 0; i < 5; i++) step(3,0,false,true,false);
  Check(!step(3,2), "long unfocused spell, Start held on return: no press");
  step(3,0); Check(step(3,2), "released with focus, then pressed: opens");
  reset(); step(1,0); step(3,0); step(3,0,false,true,false); step(3,0);
  Check(step(3,2), "Start not held on return, observed up with focus, then pressed: opens (no over-blocking)");
  reset(); step(1,0); step(3,0,false,true,false);
  Check(!step(3,2), "a pad plugged while unfocused, Start held on return: no press");
  step(3,0); Check(step(3,2), "that pad opens with a fresh press after a focused release");
  reset(); step(1,0); step(1,0,false,true,false);
  Check(!step(1,2), "the initial pad keeps Start for the pause menu across a focus change");
  // Finding 1, the gate end to end with the real Allowed(): a new pad's Start while typing never opens CSS, nor leaks out when typing ends.
  foreach (var typing in Typing) {
   reset(); step(1,0,false,Allowed()); step(3,0,false,Allowed());
   Check(!step(3,2,false,Allowed(typing)), "new pad Start while " + typing + ": CSS stays closed");
   Check(!step(3,2,false,Allowed()), typing + " ends with Start still held: no leak");
   step(3,0,false,Allowed()); Check(step(3,2,false,Allowed()), "fresh Start after " + typing + " ended opens");
  }
  // Finding 1, the condition itself: with every flag in its allowing state it holds, and each one on its own turns it off.
  Check(Allowed(), "nothing blocking: a new pad's Start may open CSS");
  foreach (var name in Names) Check(!Allowed(name), "the condition is off through " + name);
 }
 // ---- Round 3 (question 114): the inventory, an NPC dialogue and typing also keep a new pad's Start from opening CSS / the pause menu. ----
 static void JoinRound3() {
  var (gate, reset) = NewGate();
  bool step(int m, int s, bool screen = false, bool allowed = true, bool focus = true) => gate(m, s, screen, allowed, focus);
  foreach (var flag in Round3) {
   // Pad plugged in earlier, Start pressed inside the window, window closed with Start still held, then a fresh press.
   reset(); step(1,0,false,Allowed()); step(3,0,false,Allowed());
   Check(!step(3,2,false,Allowed(flag)), "new pad Start while " + flag + ": CSS stays closed");
   Check(!step(3,2,false,Allowed()), flag + " closes with Start still held: no leak");
   step(3,0,false,Allowed()); Check(step(3,2,false,Allowed()), "fresh Start after " + flag + " closed opens");
   // The pad arrives while the window is already open: the arrival waits for the first fresh Start outside it.
   reset(); step(1,0,false,Allowed()); step(3,0,false,Allowed(flag));
   Check(!step(3,2,false,Allowed(flag)), "pad plugged in during " + flag + ": its Start inside the window opens nothing");
   step(3,0,false,Allowed(flag)); step(3,0,false,Allowed());
   Check(step(3,2,false,Allowed()), "pad plugged in during " + flag + " opens with a fresh Start once the window is closed");
  }
  // An NPC dialogue is two Terraria states (talkNPC and the chat text): either one blocks, both must clear.
  reset(); step(1,0,false,Allowed()); step(3,0,false,Allowed());
  Check(!step(3,2,false,Allowed("talkingToNpc", "npcChatShown")), "NPC dialogue with both states: closed");
  step(3,0,false,Allowed());
  Check(!step(3,2,false,Allowed("talkingToNpc")), "talkNPC still set: closed");
  step(3,0,false,Allowed());
  Check(!step(3,2,false,Allowed("npcChatShown")), "chat text still shown: closed");
  step(3,0,false,Allowed());
  Check(!step(3,2,false,Allowed("inventoryOpen", "chatOpen")), "inventory and chat together: closed");
  step(3,0,false,Allowed()); Check(step(3,2,false,Allowed()), "all clear: opens");
  // Start -> pause (GamepadCapture.ForwardStart): nothing while typing, unchanged otherwise.
  Check(PauseStart(), "not typing: Start still goes to the pause menu");
  foreach (var typing in Typing) Check(!PauseStart(typing), "typing through " + typing + ": Start does not open the pause menu");
  Check(!PauseStart(Typing), "typing through every flag: Start does not open the pause menu");
  var forwarded = typeof(ControllerJoinGate).GetMethod("PauseStartForwarded");
  Check(forwarded != null && forwarded.GetParameters().Select(x => x.Name).SequenceEqual(Typing),
   "PauseStartForwarded takes exactly the four typing flags (inventory and NPC dialogue leave the pause Start unchanged)");
 }
 // Finding 1, the caller: GamepadCapture.cs (the source the private build mirrors) must feed Allowed with the flag each name stands for.
 static void Wiring() {
  var expected = new Dictionary<string, string> {
   ["direct"] = "MeleeControls.ControllersDirect", ["engineOn"] = "Common.Configs.EngineConfig.Enabled",
   ["optionsOpen"] = "Main.ingameOptionsWindow", ["fancyUi"] = "Main.inFancyUI",
   ["screenOpen"] = "Common.UI.Css.CssMatchStart.ScreenOpen", ["inputLocked"] = "Common.UI.Css.CssMatchStart.InputLocked",
   ["hudVisible"] = "Common.UI.Css.CssMatchStart.HudVisible", ["resultsActive"] = "Common.UI.Results.ResultsSystem.Active",
   ["flowBusy"] = "Common.Terrasmash.AnchorFlowSystem.Flow.Busy", ["singlePlayer"] = "Main.netMode == Terraria.ID.NetmodeID.SinglePlayer",
   ["dead"] = "Main.LocalPlayer?.dead ?? true",
   ["chatOpen"] = "Main.drawingPlayerChat", ["editingSign"] = "Main.editSign", ["editingChest"] = "Main.editChest", ["inputBlocked"] = "Main.blockInput",
   ["inventoryOpen"] = "Main.playerInventory", ["talkingToNpc"] = "(Main.LocalPlayer?.talkNPC ?? -1) >= 0",
   ["npcChatShown"] = "!string.IsNullOrEmpty(Main.npcChatText)" };
  var expectedPause = new Dictionary<string, string> {
   ["chatOpen"] = "Main.drawingPlayerChat", ["editingSign"] = "Main.editSign", ["editingChest"] = "Main.editChest", ["inputBlocked"] = "Main.blockInput" };
  var method = typeof(ControllerJoinGate).GetMethod("Allowed");
  var names = method.GetParameters().Select(x => x.Name).ToArray();
  Check(names.OrderBy(x => x).SequenceEqual(expected.Keys.OrderBy(x => x)) && names.SequenceEqual(Names), "Allowed takes exactly the tested flags, in the tested order");
  string path = null;
  foreach (var root in new[] { sourceRoot, Environment.GetEnvironmentVariable("MELEE_SOURCE_ROOT"), "../../MeleeTerraria", "../MeleeTerraria" })
   if (root != null && File.Exists(Path.Combine(root, "Common/Input/GamepadCapture.cs"))) { path = Path.GetFullPath(Path.Combine(root, "Common/Input/GamepadCapture.cs")); break; }
  Check(path != null, "GamepadCapture.cs found next to the private build (or pass src=<root of the mirrored source>)");
  if (path == null) return;
  string text = File.ReadAllText(path);
  if (control) text = text.Replace("editingChest: Main.editChest", "editingChest: false");   // the caller forgetting one flag
  if (r2gate) {   // the caller as of round 2: no round 3 argument, no pause-Start condition
   text = text.Replace("inventoryOpen: Main.playerInventory", "inventoryOpen: false").Replace("talkingToNpc: (Main.LocalPlayer?.talkNPC ?? -1) >= 0", "talkingToNpc: false")
    .Replace("npcChatShown: !string.IsNullOrEmpty(Main.npcChatText)", "npcChatShown: false").Replace("ControllerJoinGate.PauseStartForwarded(", "ControllerJoinGate.Unwired(");
  }
  if (r2gate || control3) text = text.Replace("PauseGate.Step(", "PauseGate.Unwired(");   // control3: round 3 as first written, the caller has no release wait
  Check(ReadCall(text, "ControllerJoinGate.Allowed", out var seen, out _, out _), "GamepadCapture calls ControllerJoinGate.Allowed");
  if (seen != null)
  {
   foreach (var kv in expected)
    Check(seen.TryGetValue(kv.Key, out var got) && got == kv.Value, "caller wires " + kv.Key + " to " + kv.Value + (seen.TryGetValue(kv.Key, out var g2) ? " (found: " + g2 + ")" : " (missing)"));
   Check(seen.Count == expected.Count, "the caller passes no other named argument");
  }
  // Start -> pause: SkipWhileCaptured steps PauseStartGate every tick with the typing condition, the Start mask and the focus; ForwardStart returns while it says no.
  bool stepped = ReadCall(text, "PauseGate.Step", out var gateArgs, out int gateAt, out _);
  Check(stepped, "SkipWhileCaptured steps the PauseStartGate");
  if (stepped)
  {
   var wantGate = new Dictionary<string, string> { ["startHeld"] = "start != 0", ["focused"] = "Main.hasFocus && MeleeGamepads.LastPollFocused" };
   foreach (var kv in wantGate)
    Check(gateArgs.TryGetValue(kv.Key, out var got) && got == kv.Value, "PauseGate.Step wires " + kv.Key + " to " + kv.Value + (gateArgs.TryGetValue(kv.Key, out var g4) ? " (found: " + g4 + ")" : " (missing)"));
   Check(gateArgs.TryGetValue("forwardable", out var fwd) && fwd.StartsWith("ControllerJoinGate.PauseStartForwarded(", StringComparison.Ordinal), "PauseGate.Step takes the typing condition (PauseStartForwarded)");
   Check(gateArgs.Count == 3, "PauseGate.Step passes no other named argument");
   int capture = text.IndexOf("private static bool SkipWhileCaptured(", StringComparison.Ordinal);
   int mask = text.IndexOf("start |= 1 << i", StringComparison.Ordinal);
   Check(capture >= 0 && capture < mask && mask < gateAt, "the gate is stepped inside SkipWhileCaptured, after the Start mask is read");
   Check(text.Substring(0, gateAt).TrimEnd().EndsWith("_pauseStartOpen =", StringComparison.Ordinal), "its answer is kept in _pauseStartOpen");
  }
  // The typing condition: the same four flags, no other argument.
  bool found = ReadCall(text, "ControllerJoinGate.PauseStartForwarded", out var pause, out _, out _);
  Check(found, "the pause condition calls ControllerJoinGate.PauseStartForwarded");
  if (found)
  {
   foreach (var kv in expectedPause)
    Check(pause.TryGetValue(kv.Key, out var got) && got == kv.Value, "PauseStartForwarded wires " + kv.Key + " to " + kv.Value + (pause.TryGetValue(kv.Key, out var g3) ? " (found: " + g3 + ")" : " (missing)"));
   Check(pause.Count == expectedPause.Count, "PauseStartForwarded passes no other named argument");
  }
  int forward = text.IndexOf("static void ForwardStart()", StringComparison.Ordinal);
  int write = text.IndexOf("KeyStatus[\"MapFull\"] = true", StringComparison.Ordinal);
  int guard = forward < 0 ? -1 : text.IndexOf("if (!_pauseStartOpen)", forward, StringComparison.Ordinal);
  Check(forward >= 0 && guard > forward && guard < write && text.Substring(guard + "if (!_pauseStartOpen)".Length).TrimStart().StartsWith("return;", StringComparison.Ordinal),
   "ForwardStart returns while the gate says no, before it writes MapFull");
  Check(CountOf(text, "Join.Reset()") >= 3 && CountOf(text, "PauseGate.Reset()") == CountOf(text, "Join.Reset()"), "the pause gate is reset wherever the join gate is (world load, unload, world unload)");
 }
 // ---- Round 3 edge (coordinator's decision): after typing, Start -> pause waits for an observed release (PauseStartGate). -------------------
 // The gate's emulation per control mode: control / control2 forward everything (ForwardStart before round 3); control3 blocks only while typing.
 static (Func<bool, bool, bool, bool> Step, Action Reset) NewPauseGate() {
  if (control || r2gate) return ((forwardable, held, focused) => true, () => { });
  if (control3) return ((forwardable, held, focused) => forwardable, () => { });
  var gate = new PauseStartGate(); return (gate.Step, gate.Reset);
 }
 static void PauseRelease() {
  var (gate, reset) = NewPauseGate();
  var none = Array.Empty<string>();
  bool fw(string[] flips, bool held, bool focus = true) => gate(PauseStart(flips), held, focus);
  Check(fw(none, false), "a fresh pause gate forwards (nothing held, nothing happens)");
  Check(fw(none, true), "Start held with no typing is forwarded to the pause menu, as before");
  Check(fw(none, true), "and it keeps being forwarded while held, as before");
  foreach (var typing in Typing) {
   reset();
   Check(!fw(new[] { typing }, true), "Start pressed while typing through " + typing + ": nothing is forwarded");
   Check(!fw(none, true), typing + " ends with Start still held: the pause menu does not open");
   Check(!fw(none, true), typing + " ended and Start is still held a while later: still nothing");
   Check(fw(none, false), typing + " ended, Start seen released: forwarding is allowed again");
   Check(fw(none, true), "a fresh Start after " + typing + " ended opens the pause menu");
   reset(); fw(new[] { typing }, false);
   Check(fw(none, false), typing + " ended with Start up: the first free frame sees it released");
   Check(fw(none, true), "a fresh Start after " + typing + " ended with Start up opens the pause menu");
   reset(); fw(new[] { typing }, false);
   Check(!fw(none, true), "Start pressed on the very first frame after " + typing + " ended: no release was seen yet, so press it again");
   Check(fw(none, false) && fw(none, true), "released, then pressed again: opens");
  }
  // Several typing states one after the other, or typing flickering off for a frame, keep the wait.
  reset(); fw(new[] { "chatOpen" }, true); fw(new[] { "editingSign" }, true);
  Check(!fw(none, true), "chat then sign, Start held throughout: nothing when both end");
  reset(); fw(new[] { "chatOpen" }, true); fw(none, true); fw(new[] { "editingChest" }, true);
  Check(!fw(none, true), "typing off for one frame and on again, Start held throughout: still nothing");
  Check(fw(none, false) && fw(none, true), "released, then pressed again: opens");
  // The window losing focus hands over neutral buttons: that is not a release.
  reset(); fw(new[] { "chatOpen" }, true);
  Check(!fw(none, false, false), "typing over, focus lost, neutral buttons: not a release");
  Check(!fw(none, true, true), "focus back with Start held: still nothing");
  Check(fw(none, false) && fw(none, true), "released with focus, then pressed again: opens");
  reset(); fw(new[] { "inputBlocked" }, false);
  Check(!fw(none, false, false), "typing ended while unfocused: no release seen with focus yet");
  Check(fw(none, false, true), "the first focused frame with Start up allows forwarding");
  // A new world starts clean; typing the inventory / NPC dialogue keep the pause Start as it was (they are not typing flags).
  reset(); fw(new[] { "chatOpen" }, true); reset();
  Check(fw(none, true), "after a world change (Reset) nothing waits");
 }
 static int CountOf(string text, string part) { int n = 0, at = 0; while ((at = text.IndexOf(part, at, StringComparison.Ordinal)) >= 0) { n++; at += part.Length; } return n; }
 // One call in the source text: its named arguments (whitespace squeezed; only commas at the call's own parenthesis depth split them),
 // where it starts and the text after its closing parenthesis. false when the call is not there or its parentheses do not close.
 static bool ReadCall(string text, string call, out Dictionary<string, string> args, out int at, out string after) {
  args = null; after = ""; at = text.IndexOf(call + "(", StringComparison.Ordinal);
  if (at < 0) return false;
  var found = new Dictionary<string, string>();
  void Add(string arg) {
   int colon = arg.IndexOf(':');
   if (colon > 0) found[arg.Substring(0, colon).Trim()] = string.Join(" ", arg.Substring(colon + 1).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
  }
  int open = at + call.Length, depth = 0, start = open + 1, i = open;
  for (; i < text.Length; i++) {
   char c = text[i];
   if (c == '(') depth++;
   else if (c == ')') { depth--; if (depth == 0) break; }
   else if (c == ',' && depth == 1) { Add(text.Substring(start, i - start)); start = i + 1; }
  }
  if (depth != 0) return false;
  Add(text.Substring(start, i - start));
  after = text.Substring(i + 1);
  args = found;
  return true;
 }
 static void Menus() {
  var locked = new ModeMenuSession(null) { RequireModeChoice = !control };
  Press(locked,"b"); Check(!locked.Finished, "return menu top B stays in menu");
  locked.Leave(); Check(!locked.Finished,"return menu Escape stays in menu");
  Press(locked,"a"); Check(locked.Finished && locked.Picked.HasValue,"choose mode exits normally");
  var normal = new ModeMenuSession(null); Press(normal,"b"); Check(!normal.Finished && !normal.Picked.HasValue,"ordinary top back stays");
  var songs = new List<FightSong> { FightSong.SmashRandom }; songs.AddRange(SmashFightSongs.All.Select(x => control ? new FightSong(x.File, x.MusicId, x.Title, "All songs") : x));
  Check(SmashFightSongs.All.Length == 46 && SmashFightSongs.RandomPool == 39,"catalog/random pool unchanged");
  Check(SmashFightSongs.All.All(x => x.Group != "Other"),"all disc songs have a series/source");
  Check(SmashFightSongs.All.Single(x=>x.File=="garden.hps").Group=="Donkey Kong","Kongo Jungle source");
  Check(SmashFightSongs.All.Single(x=>x.File=="saria.hps").Group=="The Legend of Zelda","alternate source follows song");
  var choice = new FightMusicChoice { SmashSong="castle.hps" };
  var music = new FightMusicMenu(choice,songs,new[] { FightSong.TerrariaAutomatic, FightSong.Terraria(1,"Day"), FightSong.Terraria(90,"Otherworld Day","Terraria: Otherworld") });
  music.OpenList(true);
  var groups = music.List.ToArray();
  Check(groups.Length==17,"Random plus 16 series/source groups");
  var visited = new HashSet<string>();
  foreach(var group in groups.Where(x=>x.MusicId==-1)) {
   int i=music.List.ToList().FindIndex(x=>x.Group==group.Group && x.MusicId==-1);
   Check(!music.Pick(i) && music.InGroup,"A opens group without choosing a song");
   Check(choice.SmashSong=="castle.hps","browsing does not alter saved song");
   foreach(var song in music.List) { Check(song.Group==group.Group,"group contains only own source"); visited.Add(song.File); }
   Check(music.BackToGroups(out int back) && music.List[back].Group==group.Group,"B returns to same source");
  }
  Check(visited.SetEquals(SmashFightSongs.All.Select(x=>x.File)),"every song reachable exactly in source groups");
  music.OpenList(false); Check(music.List.Count==3,"Terraria and Otherworld separated");
  music.Pick(2); Check(music.List.Count==1 && music.List[0].MusicId==90,"Otherworld catalog");
  Check(music.Pick(0) && choice.TerrariaSong==90,"song choice retains original ID");
  // Exercise the actual session and painter, both category and song pages.
  var s=new ModeMenuSession(null,3,music); Press(s,"a");
  for(int i=0;i<5;i++) Press(s,"down"); Press(s,"a");
  Check(s.Screen==MenuScreen.SongList,"Custom Rules opens source browser"); Paint(s);
  Press(s,"down"); Press(s,"a"); Check(music.InGroup && s.Screen==MenuScreen.SongList,"session enters source"); Paint(s);
  Press(s,"b"); Check(!music.InGroup && s.Screen==MenuScreen.SongList,"session B source level");
  Press(s,"a"); Press(s,"a"); Check(s.Screen==MenuScreen.Rules && s.Cursor==5,"choose song returns to same custom rule");
  Press(s,"a"); Press(s,"b"); Check(s.Screen==MenuScreen.Rules && s.Cursor==5,"source B returns to same custom rule");
 }
 static void Paint(ModeMenuSession s) {
  var c=new Canvas(); ModeMenuPainter.Draw(c,s,new CssView(0,0,1920,1080),1920,1080,ModeMenuSession.Hint);
  for(int i=s.FirstRow;i<s.FirstRow+s.VisibleRowCount;i++) {
   var t=c.Texts.Single(x=>x.Text==s.Label(i)); int gray=i==s.Cursor?0:102;
   Check(t.Color.R==gray && t.Color.G==gray && t.Color.B==gray && !t.Outline,"song/category uses rules ink without outline");
  }
 }
 static void Tags() {
  string files=Environment.GetEnvironmentVariable("TERRASMASH_FILES");
  if(string.IsNullOrWhiteSpace(files)||!Directory.Exists(files)){Console.WriteLine("SKIP player tags: TERRASMASH_FILES is absent. TEST SKIP");return;}
  var model=PlayerTagModel.TryLoad(files,out var why);
  Check(model!=null,"real IfAll model loads: "+why); if(model==null)return;
  var arrow=model.Parts.Single(p=>p.Textured && p.Texture.W==16 && p.Texture.H==44 && p.AnimImages.Length==0);
  var reference=new PlayerTagModel(); reference.Parts.Add(arrow);
  foreach(float frame in new float[]{0,1,2,3,4,5,10,15,18,19}) foreach(float ppu in new float[]{10,22.5f,45}) {
   var full=model.Bake(frame,ppu); var min=model.Bake(frame,ppu,!control); var expected=reference.Bake(frame,ppu);
   Check(min!=null && min.Rgba.SequenceEqual(expected.Rgba) && min.OriginX==expected.OriginX && min.OriginY==expected.OriginY,"arrow-only exactly original DObj pixels/color/anchor");
   Check(min.H<full.H,"minimal removes text above arrow");
  }
  var cache=new PlayerTagCache<object>(model,"",Array.Empty<string>());
  int uploads=0,drops=0;
  object Upload(PlayerTagModel.Picture p){uploads++;return p;}
  cache.TryPicture(0,10,Upload,_=>drops++,out var fullPic,out _);
  cache.TryPicture(0,10,Upload,_=>drops++,out var minPic,out _,true);
  cache.TryPicture(0,10,Upload,_=>drops++,out var again,out _,true);
  Check(uploads==2 && ReferenceEquals(minPic.Image,again.Image) && !ReferenceEquals(fullPic.Image,minPic.Image),"cache isolates styles and reuses arrow texture");
  cache.TryPicture(0,20,Upload,_=>drops++,out _,out _,true); Check(drops==2,"resize disposes both cached styles");
 }
 sealed class Canvas : ICssCanvas {
  public List<(string Text,CssColor Color,bool Outline)> Texts=new();
  public void Rect(float x,float y,float w,float h,CssColor c){}
  public void Gradient(float x,float y,float w,float h,CssColor a,CssColor b){}
  public void Circle(float x,float y,float r,CssColor c){}
  public void Ring(float x,float y,float r,float t,CssColor c){}
  public void Line(float x,float y,float xx,float yy,float t,CssColor c){}
  public void Text(string s,float x,float y,float size,CssColor c,float align,bool outline)=>Texts.Add((s,c,outline));
  public float TextWidth(string s,float size)=>s.Length*size*.5f;
  public bool Image(string key,float x,float y,float w,float h,CssColor tint)=>false;
  public void Clip(float x,float y,float w,float h){}
  public void Unclip(){}
 }
}
