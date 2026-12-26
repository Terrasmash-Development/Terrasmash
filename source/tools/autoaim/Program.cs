// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Input;
int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + name); } }
AimCandidate N(int id, float x, bool valid = true, ulong gen = 1, bool alive = true, int priority = 0, bool suppressed = false) => new(id, x, 0, priority, valid, gen, alive, suppressed: suppressed);
var aim = new AutoAimTargeting();
AimCandidate[] scene = Array.Empty<AimCandidate>();
void Tick(int buttons = 0, float facing = 1) => aim.Update(scene, scene.Length, 0, 0, facing, buttons);
void Fresh() { aim.Reset(); scene = Array.Empty<AimCandidate>(); Tick(); }

// Acquisition: nearest of equal tier; stable Id tie regardless of array order.
Fresh(); scene = new[] { N(0, 300), N(1, 100) }; Tick(1);
Check(aim.Enabled && aim.Target == 1, "initial acquisition nearest");
Tick(1); Check(aim.Enabled, "held Down does not re-toggle");
Tick(0); Tick(1); Check(!aim.Enabled && aim.Target == -1, "single fresh Down releases lock");
Fresh(); scene = new[] { N(7, 100), N(2, 100) }; Tick(1);
Check(aim.Target == 2, "distance tie resolves by lowest Id");
Fresh(); scene = new[] { N(2, 100), N(7, 100) }; Tick(1);
Check(aim.Target == 2, "Id tie independent of array order");

// Priority: boss > subboss > normal, then distance.
Fresh(); scene = new[] { N(0, 100), N(1, 500, priority: 2) }; Tick(1);
Check(aim.Target == 1, "frontal boss beats nearer normal");
Fresh(); scene = new[] { N(0, 100, priority: 1), N(1, 50) }; Tick(1);
Check(aim.Target == 0, "frontal subboss beats nearer normal");
Fresh(); scene = new[] { N(0, 500, priority: 2), N(1, 100, priority: 1) }; Tick(1);
Check(aim.Target == 0, "boss beats subboss");

// On-screen category wins regardless of the fighter's facing (U11).
Fresh(); scene = new[] { N(0, 1000), N(1, -50, priority: 2) }; Tick(1);
Check(aim.Target == 1, "on-screen rear boss outranks normal regardless of facing");
// All behind: rear/lateral fallback, tier first then proximity.
Fresh(); scene = new[] { N(0, -300), N(1, -100, priority: 2) }; Tick(1);
Check(aim.Target == 1, "all-behind fallback picks tier then distance");
Fresh(); scene = new[] { N(0, -100), N(1, -300, priority: 2) }; Tick(1);
Check(aim.Target == 1, "all-behind fallback boss at any distance");

// Retention: identity survives newcomers, turning, range, LOS and NaN poses.
scene[0] = N(0, -100, priority: 0); scene[1] = N(1, 10, priority: 2); Tick();
Check(aim.Target == 1, "newcomer boss cannot steal identity");
Tick(facing: -1); Check(aim.Target == 1, "facing retains identity");
scene[1] = N(1, 20000); Tick(); Check(aim.Target == 1, "range retains identity");
scene[1] = N(1, -100, valid: false); Tick(); Check(aim.Target == 1, "LOS retains identity");
scene[1] = N(1, float.NaN, valid: false); Tick(); Check(aim.Target == 1, "invalid vector retains identity");
scene[1] = N(1, -100); Tick();

// Succession: death with a successor re-locks in the same update, by the same policy.
scene[1] = N(1, -100, alive: false); Tick();
Check(aim.Enabled && aim.Target == 0, "death succeeds to rear fallback same update");
scene[0] = N(0, -50, alive: false); Tick();
Check(!aim.Enabled && aim.Target == -1, "death without successor turns OFF");
Check(aim.TargetGeneration == 0, "no successor clears generation");

// OFF stays OFF: enemy arrival never self-arms; one fresh Down acquires; no double toggle.
scene = new[] { N(0, 100) }; Tick();
Check(!aim.Enabled && aim.Target == -1, "OFF persists after enemy arrival");
Tick(1); Check(aim.Enabled && aim.Target == 0, "single fresh Down acquires");
Tick(0); Tick(1); Check(!aim.Enabled, "second fresh Down releases (no double toggle)");

// Held Down through loss and revival never reactivates; a valid release+press does.
scene[0] = N(0, 100, alive: false); Tick(1);
Check(!aim.Enabled && aim.Target == -1, "held Down through death stays OFF");
scene[0] = N(0, 100); Tick(1);
Check(!aim.Enabled && aim.Target == -1, "held Down cannot acquire new arrival");
Tick(0); Tick(1);
Check(aim.Enabled && aim.Target == 0, "release then fresh Down reacquires");

// Despawn and same-slot recycling are explicit succession, never accidental inheritance.
scene[0] = N(0, 100, valid: false, alive: false); Tick();
Check(!aim.Enabled && aim.Target == -1, "despawn without successor turns OFF");
scene = new[] { N(0, 100), N(1, 300) }; Tick(1);
Check(aim.Target == 0, "locked nearest for recycle check");
scene[0] = N(0, 100, gen: 2); Tick();
Check(aim.Enabled && aim.Target == 0 && aim.TargetGeneration == 2, "recycled slot wins by policy with fresh identity, no inheritance");
scene[1] = N(1, 300, gen: 2); Tick();
Check(aim.Enabled && aim.Target == 0, "successor identity retained over another recycle");

// Range boundary: inclusive at 1600, exclusive beyond; an existing lock is retained beyond range.
Fresh(); scene = new[] { N(0, AutoAimTargeting.Range) }; Tick(1);
Check(aim.Target == 0, "range boundary inclusive");
Fresh(); scene = new[] { N(0, AutoAimTargeting.Range + 0.5f) }; Tick(1);
Check(!aim.Enabled && aim.Target == -1, "beyond range does not acquire");
scene = new[] { N(0, 100) }; Tick(0); Tick(1);
scene[0] = N(0, AutoAimTargeting.Range + 0.5f); Tick();
Check(aim.Enabled && aim.Target == 0, "existing lock retained beyond range");

// Cycling: spatial order, wrap, rear-pool cycle, right precedence, Down owns the frame.
Fresh(); scene = new[] { N(0, 100), N(1, 300) }; Tick(1);
Tick(); Tick(4); Check(aim.Target == 1, "right cycles forward");
Tick(); Tick(4); Check(aim.Target == 0, "right wraps");
Tick(); Tick(2); Check(aim.Target == 1, "left wraps");
scene = new[] { N(0, -100), N(1, -200), N(2, -300) }; Tick();
Check(aim.Enabled && aim.Target == 1, "identity retained when pool moves behind");
Tick(); Tick(4); Check(aim.Target == 0, "right cycles the rear pool to nearest");
Tick(); Tick(4); Check(aim.Target == 2, "right wraps the rear pool");
Tick(); Tick(6); Check(aim.Target == 1, "right precedes when both press");
Tick(5); Check(!aim.Enabled && aim.Target == -1, "Down+Right same frame releases without cycling");
Tick(4); Check(!aim.Enabled && aim.Target == -1, "L/R cannot re-enable the same frame");
Tick(); Tick(1); Check(aim.Enabled && aim.Target == 0, "Down owns the frame; cycle waits for its own press");

// Input guards and degenerate inputs.
Fresh(); Tick(1); Check(!aim.Enabled, "empty scene acquires nothing");
aim.Update(null, int.MaxValue, 0, 0, 1, 1); aim.Update(null, -1, 0, 0, 1, 4);
Check(!aim.Enabled && aim.Target == -1, "null/count clamp safe");
scene = new[] { N(0, 100, valid: false), N(1, -200, valid: false) }; Tick(1);
Check(!aim.Enabled, "no eligible candidate anywhere stays OFF");
Check(!AutoAimTargeting.InView(N(-1, 1), 0, 0, 1), "negative ID rejected");
Check(!AutoAimTargeting.InView(N(0, float.PositiveInfinity), 0, 0, 1), "infinite rejected");
Check(!AutoAimTargeting.InView(N(0, float.NaN), 0, 0, 1), "NaN never eligible");

// R25: with no visible ring (dead, invalid or off-screen lock) one fresh Down selects; a visible ring still releases.
void Seen(int buttons, bool visible) => aim.Update(scene, scene.Length, 0, 0, 1, buttons, markVisible: visible);
Fresh(); scene = new[] { N(0, 100), N(1, 900) }; Tick(1); Tick();
scene[0] = N(0, 100, alive: false); Tick();
Check(aim.Enabled && aim.Target == 1, "R25 setup: death succeeds to a far (unseen) candidate");
scene = new[] { scene[0], scene[1], N(2, 300) }; Tick();
Check(aim.Target == 1, "R25 setup: newcomer does not steal the unseen lock");
Check(aim.NeedsSelection(scene, scene.Length, 1, true, markVisible: false) && !aim.NeedsSelection(scene, scene.Length, 1, true, markVisible: true),
    "R25 unseen-lock Down needs selection facts; visible-lock Down does not");
Seen(1, false); Check(aim.Enabled && aim.Target == 2, "R25 one Down with unseen lock marks the new target");
Seen(1, false); Check(aim.Enabled && aim.Target == 2, "R25 held Down does not re-select");
Seen(0, true); Seen(1, true); Check(!aim.Enabled && aim.Target == -1, "R25 visible ring: one Down releases");
Seen(0, false); Seen(1, false); Check(aim.Enabled && aim.Target == 2, "R25 then one Down acquires");
Fresh(); scene = new[] { N(0, 100), N(1, 300) }; Tick(1); Tick();
scene[0] = N(0, 100, valid: false); Tick(); Check(aim.Target == 0, "R25 setup: invalid-but-alive lock retained");
Seen(1, false); Check(aim.Enabled && aim.Target == 1, "R25 one Down replaces an invalid (unmarked) lock");
Fresh(); scene = new[] { N(0, 100), N(1, 300) }; Tick(1); Tick();
scene[0] = N(0, 100, alive: false); Seen(1, false);
Check(aim.Enabled && aim.Target == 1, "R25 Down in the first frame after death selects (no stale release)");
Fresh(); scene = new[] { N(0, 100) }; Tick(1); Tick();
scene[0] = N(0, 100, alive: false); Seen(1, false);
Check(!aim.Enabled && aim.Target == -1, "R25 Down after death with nothing to select stays OFF");
Fresh(); scene = new[] { N(0, 100) }; Tick(1); Tick(); Seen(1, false);
Check(!aim.Enabled && aim.Target == -1, "R25 unseen lock that policy re-picks is released (Down can always switch off)");
Seen(0, false); Seen(1, false); Check(aim.Enabled && aim.Target == 0, "R25 next Down re-acquires it");

// U11: only on-screen enemies are marked (Down, Left/Right, succession); an off-screen lock is remembered, not replaced.
// Step passes the ring's visibility the way production does: live lock, same identity, valid and on screen.
AimCandidate V(int id, float x, bool on = true, bool alive = true, ulong gen = 1, int priority = 0, bool suppressed = false) => new(id, x, 0, priority, true, gen, alive, onScreen: on, suppressed: suppressed);
bool Ring() => aim.Enabled && scene.Any(n => n.Id == aim.Target && n.Generation == aim.TargetGeneration && n.Alive && n.Valid && n.OnScreen && !n.Suppressed);
void Step(int buttons = 0) => aim.Update(scene, scene.Length, 0, 0, 1, buttons, markVisible: Ring());
Check(AutoAimTargeting.Eligible(V(0, 100, on: false), 0, 0) && !AutoAimTargeting.Markable(V(0, 100, on: false), 0, 0)
    && AutoAimTargeting.Markable(V(0, 100), 0, 0), "U11 Markable = Eligible AND on screen");
// Rule 1: acquisition, cycling and succession.
Fresh(); scene = new[] { V(0, 100, on: false), V(1, 500) }; Step(1);
Check(aim.Enabled && aim.Target == 1, "U11-1 Down skips a nearer off-screen enemy");
Fresh(); scene = new[] { V(0, 100, on: false, priority: 3), V(1, 500) }; Step(1);
Check(aim.Enabled && aim.Target == 1, "U11-1 an off-screen boss never outranks a visible enemy");
Fresh(); scene = new[] { V(0, 100, on: false) }; Step(1);
Check(!aim.Enabled && aim.Target == -1, "U11-1 Down with nothing on screen marks nothing");
Fresh(); scene = new[] { V(0, 100), V(1, 200, on: false), V(2, 900) }; Step(1); Step();
scene[0] = V(0, 100, alive: false); Step();
Check(aim.Enabled && aim.Target == 2 && Ring(), "U11-1 death succeeds only to an on-screen enemy");
Fresh(); scene = new[] { V(0, 100), V(1, 200, on: false) }; Step(1); Step();
scene[0] = V(0, 100, alive: false); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-1 death with nothing on screen cancels the auto-mark (OFF)");
scene[1] = V(1, 200); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-1 an enemy coming on screen later does not re-arm OFF aim");
Fresh(); scene = new[] { V(0, 100), V(1, 200, on: false), V(2, 300) }; Step(1); Step();
Step(4); Check(aim.Target == 2, "U11-1 Right skips an off-screen enemy");
Step(); Step(4); Check(aim.Target == 0, "U11-1 Right wraps inside the on-screen pool");
Step(); Step(2); Check(aim.Target == 2, "U11-1 Left wraps inside the on-screen pool");
// Rule 2: an off-screen lock is remembered by Id+Generation and its ring returns with it.
Fresh(); scene = new[] { V(0, 100), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step();
Check(aim.Enabled && aim.Target == 0 && !Ring(), "U11-2 lock leaving the screen is remembered without a ring");
Step(); Check(aim.Target == 0, "U11-2 a visible enemy does not replace the remembered lock by itself");
scene[0] = V(0, 100); Step();
Check(aim.Enabled && aim.Target == 0 && Ring(), "U11-2 the same enemy back on screen restores the ring");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step();
scene[0] = V(0, 100, on: false, gen: 2); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-2 a recycled slot ends the remembered identity (nothing visible: OFF)");
scene[0] = V(0, 100, gen: 2); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-2 the recycled NPC on screen is never restored as the old lock");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step();
scene[0] = V(0, 100, gen: 2); Step();
Check(aim.Enabled && aim.Target == 0 && aim.TargetGeneration == 2, "U11-2 a recycled slot on screen is a new identity by succession, not a restore");
// Rule 3: one Down (or Left/Right) with a remembered lock marks a visible enemy; with none visible nothing changes.
Fresh(); scene = new[] { V(0, 100), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); Step(1);
Check(aim.Enabled && aim.Target == 1 && Ring(), "U11-3 one Down with a remembered lock marks a visible enemy");
scene[0] = V(0, 100); Step(); Check(aim.Target == 1, "U11-3 the replaced lock is forgotten when it returns");
Fresh(); scene = new[] { V(0, 100, priority: 3), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false, priority: 3); Step(); Step(1);
Check(aim.Enabled && aim.Target == 1, "U11-3 an off-screen boss lock does not block marking a visible enemy");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); Step(1);
Check(aim.Enabled && aim.Target == 0 && !Ring(), "U11-3 Down with nothing visible keeps remembering");
Step(); Step(1); Check(aim.Enabled && aim.Target == 0, "U11-3 a second Down with nothing visible keeps remembering");
scene[0] = V(0, 100); Step(); Check(Ring() && aim.Target == 0, "U11-3 remembered lock returns with its ring after those presses");
Fresh(); scene = new[] { V(0, 100), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); Step(4);
Check(aim.Target == 1 && Ring(), "U11-3 Right from a remembered lock marks a visible enemy");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); Step(4); Step(); Step(2);
Check(aim.Enabled && aim.Target == 0, "U11-3 Left/Right with nothing visible keep remembering");
// Rule 4: forgotten on death/despawn, on a new mark (above) and on explicit OFF.
Fresh(); scene = new[] { V(0, 100), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); scene[0] = V(0, 100, on: false, alive: false); Step();
Check(aim.Enabled && aim.Target == 1 && Ring(), "U11-4 remembered lock dying succeeds to a visible enemy");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false); Step(); scene[0] = V(0, 100, on: false, alive: false); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-4 remembered lock despawning with nothing visible: OFF");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step(); Step(1);
scene[0] = V(0, 100, on: false); Step(); scene[0] = V(0, 100); Step();
Check(!aim.Enabled && aim.Target == -1, "U11-4 explicit OFF forgets: the enemy returning is not re-marked");

// R21 input state machine: the toggle binding's tap/hold classifier, one row per press/hold/release sequence. Tokens, one host
// update each unless counted: D<n> = n accepted held samples, U<n> = n accepted released samples, G<n> = n gated held samples
// (focus, chat, disconnected or reassigned controller), g<n> = n gated released samples. Expected: "event@update" (1-based).
(string Sequence, string Expected, string Name)[] holdTable =
{
    ("D1 U1", "Tap@2", "press and release: one tap, on the release"),
    ("D59 U1", "Tap@60", "59 held samples (< 1 s): one tap on the release"),
    ("D60 U1", "Hold@60", "60 held samples (1 s): one hold on the 60th update; its release is nothing"),
    ("D120 U1", "Hold@60", "held 2 s: one hold, never repeated, release is nothing"),
    ("D600 U5", "Hold@60", "held 10 s: still one hold"),
    ("D1 U1 D1 U1", "Tap@2 Tap@4", "two quick taps: two taps"),
    ("D59 U1 D59 U1", "Tap@60 Tap@120", "two long taps do not add up to a hold"),
    ("D60 U1 D60 U1", "Hold@60 Hold@121", "hold, release, hold again: the second hold toggles back"),
    ("D30 g1 U1", "", "focus lost mid-press, released while gated: no tap (no fake release)"),
    ("D30 G1 D40 U1", "", "gated mid-press, still held after: blocked until released, no hold either"),
    ("D30 g1 U1 D1 U1", "Tap@34", "after the cancelled press, a new press and release is a tap"),
    ("G1 D10 U1", "", "a press first seen while gated is not a press"),
    ("G1 D70 U1", "", "nor a hold"),
    ("g1 D1 U1", "", "gated, then a held first accepted sample: it may have begun in the gate, so it is no press"),
    ("g1 U1 D1 U1", "Tap@4", "gated, seen released, then a real press and release: tap"),
    ("D60 G1 U1 D1 U1", "Hold@60 Tap@64", "a gate after the hold changes nothing; the next press taps"),
    ("D59 G1 D1 U1", "", "gated on the 60th update: no hold, no tap"),
    ("U3", "", "never pressed: nothing"),
};
foreach (var row in holdTable)
{
    var hold = new AutoAimHold();
    var got = new List<string>();
    int update = 0;
    foreach (string token in row.Sequence.Split(' '))
        for (int i = 0, n = int.Parse(token[1..]); i < n; i++)
        {
            var e = hold.Step(token[0] is 'D' or 'G', token[0] is 'D' or 'U');
            update++;
            if (e != AutoAimHold.Event.None) got.Add(e + "@" + update);
        }
    Check(string.Join(" ", got) == row.Expected, "R21 hold table: " + row.Sequence + " -> [" + row.Expected + "] " + row.Name + " (got [" + string.Join(" ", got) + "])");
}
Check(AutoAimHold.HoldUpdates == 60, "R21 one second is 60 host updates");
{
    // The classifier is the port's: SuspendInput (a gate, a controller or session change in AutoAimSystem) cancels a press in progress.
    var port = new AutoAimTargeting();
    for (int i = 0; i < 30; i++) port.Down.Step(true, true);
    port.SuspendInput();
    var e = AutoAimHold.Event.None;
    for (int i = 0; i < 40; i++) e = port.Down.Step(true, true) == AutoAimHold.Event.None ? e : AutoAimHold.Event.Hold;
    Check(e == AutoAimHold.Event.None && port.Down.Step(false, true) == AutoAimHold.Event.None, "R21 SuspendInput cancels the port's hold in progress");
    port.Reset(preserveInput: true);
    for (int i = 0; i < 5; i++) port.Down.Step(true, true);
    Check(port.Down.HeldUpdates == 5, "R21 a lock reset keeps the input state (preserveInput)");
    port.Reset();
    Check(port.Down.HeldUpdates == 0 && port.Down.Step(false, true) == AutoAimHold.Event.None, "R21 a full reset forgets the press");
}

// R21 acquisition rules in Auto Aim Assist Mode (policy only; bit 1 is the classifier's tap).
// The player's own one-second hold (byHold): entering the mode this way arms the marker. The host's sync of the saved mode does not (autoaim-self below).
void Assist(bool on) => aim.SetAssist(on, byHold: true);
Fresh(); Assist(true); scene = Array.Empty<AimCandidate>(); Step();
Check(aim.Enabled && aim.Target == -1, "R21 mode on an empty screen: armed, searching, no lock");
Check(aim.NeedsSelection(scene, scene.Length, 0, true), "R21 a searching marker asks for selection facts");
scene = new[] { V(0, 300, on: false) }; Step();
Check(aim.Enabled && aim.Target == -1, "R21 an off-screen enemy is not taken");
scene = new[] { V(0, 300, on: false), V(1, 500) }; Step();
Check(aim.Enabled && aim.Target == 1 && Ring(), "R21 the first enemy coming on screen is marked without a press");
Check(!aim.NeedsSelection(scene, scene.Length, 0, true), "R21 a held on-screen lock needs no selection facts");
scene = new[] { V(0, 300, on: false), V(1, 500), V(2, 100, priority: 2) }; Step();
Check(aim.Target == 1, "R21 an on-screen lock is kept: a nearer boss never takes it");
scene[1] = V(1, 500, on: false); Step();
Check(aim.Target == 2 && Ring(), "R21 the lock leaving the screen: the best on-screen enemy takes the marker");
scene[1] = V(1, 500); Step();
Check(aim.Target == 2, "R21 the old lock coming back does not take it back");
scene = new[] { V(2, 100, on: false) }; Step();
Check(aim.Enabled && aim.Target == 2 && !Ring(), "R21 nobody on screen: the lock that left is remembered");
Check(aim.NeedsSelection(scene, scene.Length, 0, true), "R21 a remembered lock in the mode asks for selection facts");
scene = new[] { V(2, 100) }; Step();
Check(aim.Target == 2 && Ring(), "R21 the remembered lock returns with its ring");
scene = new[] { V(2, 100, alive: false) }; Step();
Check(aim.Enabled && aim.Target == -1, "R21 death with nobody on screen: searching (U11 exception), not OFF");
scene = new[] { V(2, 100, alive: false), V(3, 700) }; Step();
Check(aim.Target == 3 && Ring(), "R21 then the next enemy on screen is marked");
scene = new[] { V(3, 700, alive: false), V(4, 300), V(5, 200) }; Step();
Check(aim.Target == 5, "R21 death with enemies on screen succeeds by the usual policy");
scene = new[] { V(4, 300), V(5, 200, gen: 2) }; Step();
Check(aim.Target == 5 && aim.TargetGeneration == 2, "R21 a recycled slot is a new identity, taken by the usual succession");
Step(4); Step(); Check(aim.Target == 4, "R21 Right cycles in the mode");
Step(2); Step(); Check(aim.Target == 5, "R21 Left cycles in the mode");
Step(4); Step();
scene[0] = new(4, 300, 0, 0, false, 1, true, 0, true); Step();
Check(aim.Target == 5 && Ring(), "ANS assist replaces an invulnerable on-screen lock");
scene[0] = V(4, 300); Step();
// Down in the mode: OFF stays OFF (no searching) until the next Down, which marks or arms again.
Step(1); Step();
Check(!aim.Enabled && aim.Target == -1, "R21 Down on the visible ring switches the marker off in the mode");
scene = new[] { V(4, 300, alive: false), V(6, 100) }; Step(); Step();
Check(!aim.Enabled, "R21 switched off: no searching, a new enemy is not marked");
Step(1); Step();
Check(aim.Enabled && aim.Target == 6, "R21 the next Down switches it on and marks");
Step(1); Step(); scene = Array.Empty<AimCandidate>(); Step(1); Step();
Check(aim.Enabled && aim.Target == -1, "R21 Down with nothing to mark arms the marker in the mode");
scene = new[] { V(7, 100) }; Step();
Check(aim.Target == 7, "R21 armed by Down: the next enemy on screen is marked");
// Entering and leaving the mode.
Assist(false); Check(aim.Enabled && aim.Target == 7, "R21 leaving the mode keeps a real lock as a normal one");
scene = new[] { V(7, 100, alive: false) }; Step();
Check(!aim.Enabled, "R21 back in the normal mode, death with nothing on screen switches OFF (U11)");
scene = new[] { V(8, 100) }; Step(); Check(!aim.Enabled, "R21 normal mode: a newcomer does not re-arm OFF aim");
Assist(true); Step(); Check(aim.Enabled && aim.Target == 8, "R21 entering the mode arms the marker at once");
scene = Array.Empty<AimCandidate>(); Step(); Assist(false);
Check(!aim.Enabled && aim.Target == -1, "R21 leaving the mode while searching switches the marker off");
// autoaim-self (was "a Down with nothing visible in the mode stays armed"): every change now shows a notice, so an OFF is never an
// invisible one. A tap on an armed marker with nothing to mark switches it OFF; the next enemy is NOT marked by itself.
Assist(true); Step(); Check(aim.Enabled && aim.Target == -1 && aim.Wanted, "autoaim-self setup: the hold entering the mode arms an empty marker");
Step(1); Step(); scene = new[] { V(9, 100) }; Step();
Check(!aim.Enabled && aim.Target == -1 && !aim.Wanted, "autoaim-self a tap on an armed marker with nothing to mark switches it OFF: the enemy coming on screen is not marked by itself");
Step(1); Step(); Check(aim.Enabled && aim.Target == 9, "autoaim-self the next tap marks the enemy on screen");
Step(1); Step(); Check(!aim.Enabled, "R21 setup: switched off in the mode");
aim.Reset(preserveInput: true); Step(); Step();
Check(!aim.Enabled && aim.Target == -1 && !aim.Wanted, "autoaim-self a lock reset (KO, respawn, new fighter, session, match) keeps a Down OFF OFF in the mode: nothing is marked by itself");
Step(1); Step(); Check(aim.Enabled && aim.Target == 9, "autoaim-self setup: a tap switches it back on");
aim.Reset(preserveInput: true); Step();
Check(aim.Enabled && aim.Target == 9 && aim.Wanted, "autoaim-self a lock reset keeps an ON marker ON in the mode: it re-arms and marks (it never went off)");
// Review L3: leaving and re-entering the mode forgets a Down OFF (SetAssist clears the pause).
Step(1); Step(); Check(!aim.Enabled, "R21 setup: switched off by Down in the mode");
Assist(false); Step(); Check(!aim.Enabled, "R21 leaving the mode while switched off: OFF");
Assist(true); Step(); Check(aim.Enabled && aim.Target == 9, "R21 re-entering the mode after a Down OFF arms and marks at once");
Assist(false);
// autoaim-self: the host re-applies the saved mode every update (world entry, a load, AutoAimAssistPlayer.IsOn). That restore is
// not the player's hold: it never turns the aim on. Only a tap (or the hold) does; a new world (Forget) starts OFF.
Fresh(); scene = new[] { V(10, 100) }; aim.SetAssist(true); Step(); Step();
Check(aim.Assist && !aim.Enabled && aim.Target == -1 && !aim.Wanted, "autoaim-self the saved mode restored at world entry arms nothing: no enemy is marked without a tap");
Check(!aim.NeedsSelection(scene, scene.Length, 0, true), "autoaim-self an OFF marker in the restored mode asks for no selection facts");
Step(1); Step(); Check(aim.Enabled && aim.Target == 10 && aim.Wanted, "autoaim-self then one tap marks, in the mode");
aim.SetAssist(true); aim.SetAssist(false); aim.SetAssist(true); Step();
Check(aim.Enabled && aim.Target == 10, "autoaim-self a re-applied mode keeps a real lock");
scene = Array.Empty<AimCandidate>(); Step(); Check(aim.Enabled && aim.Target == -1, "autoaim-self setup: the lock gone, the ON marker searches");
aim.SetAssist(false); aim.SetAssist(true); scene = new[] { V(11, 100) }; Step(); Step();
Check(!aim.Enabled && aim.Target == -1, "autoaim-self a mode that flickers off and back without the hold leaves the emptied marker OFF: it never re-arms by itself");
Step(1); Step(); Check(aim.Enabled && aim.Target == 11, "autoaim-self setup: ON again by a tap");
aim.Forget(); scene = new[] { V(11, 100), V(12, 200) }; Step(); Step();
Check(aim.Assist && !aim.Enabled && aim.Target == -1 && !aim.Wanted, "autoaim-self a new world (Forget) starts the aim OFF, also in the mode with the switch ON before");
aim.Reset(preserveInput: true); Step();
Check(!aim.Enabled, "autoaim-self and a lock reset after it still turns nothing on");
// Edge, not level: a Down already held when the aim starts listening is no tap (the classifier gives the tap on a release that
// follows its own press), and a Down held on and on never repeats one. Bit 1 of Update is that tap only.
{
    var edge = new AutoAimTargeting(); edge.SetAssist(true);
    var seen = new[] { V(0, 100) };
    edge.SuspendInput();                       // a session, controller or gate change: what is held now was pressed before
    int taps = 0;
    for (int i = 0; i < 30; i++) { var e = edge.Down.Step(true, true); taps += e == AutoAimHold.Event.Tap ? 1 : 0; edge.Update(seen, 1, 0, 0, 1, e == AutoAimHold.Event.Tap ? 1 : 0); }
    { var e = edge.Down.Step(false, true); taps += e == AutoAimHold.Event.Tap ? 1 : 0; edge.Update(seen, 1, 0, 0, 1, e == AutoAimHold.Event.Tap ? 1 : 0); }
    Check(taps == 0 && !edge.Enabled, "autoaim-self a Down held across a reset is no tap when it is released: the aim stays OFF");
    for (int i = 0; i < 200; i++) { var e = edge.Down.Step(true, true); taps += e == AutoAimHold.Event.Tap ? 1 : 0; }
    Check(taps == 0, "autoaim-self a Down held for 200 updates gives no tap (one hold only, at one second)");
}

// Four independent ports; one port releasing does not touch the others.
var ports = Enumerable.Range(0, 4).Select(_ => new AutoAimTargeting()).ToArray();
scene = new[] { N(0, 100), N(1, 200), N(2, 300), N(3, 400) };
for (int p = 0; p < 4; p++) {
 ports[p].Update(scene, 4, 0, 0, 1, 1);
 for (int i = 0; i < p; i++) { ports[p].Update(scene, 4, 0, 0, 1, 0); ports[p].Update(scene, 4, 0, 0, 1, 4); }
}
for (int p = 0; p < 4; p++) Check(ports[p].Target == p, "independent port " + p);
ports[0].Update(scene, 4, 0, 0, 1, 0); ports[0].Update(scene, 4, 0, 0, 1, 1);
Check(!ports[0].Enabled && ports.Skip(1).All(p => p.Enabled), "P1-only OFF");

// G18: a swallowed enemy (Suppressed) is dropped for every port, skipped by acquisition, cycling and succession, and lockable again
// after it comes back. Valid == false still keeps the lock (the LOS test above); Valid false does not stand in for a swallow.
Check(!AutoAimTargeting.ExcludedFromLockOn(false, false)
    && AutoAimTargeting.ExcludedFromLockOn(true, false)
    && AutoAimTargeting.ExcludedFromLockOn(false, true)
    && AutoAimTargeting.ExcludedFromLockOn(true, true), "G18 excluded only when hidden or in the egg");
Assist(false);
Fresh(); scene = new[] { N(0, 200), N(1, 10, suppressed: true) }; Tick(1);
Check(aim.Enabled && aim.Target == 0, "G18 tap skips a nearer swallowed enemy");
Fresh(); scene = new[] { N(1, 10) }; Tick(1);
scene = new[] { N(0, 50), N(1, 10, suppressed: true) }; Tick();
Check(aim.Enabled && aim.Target == 0, "G18 a swallowed lock succeeds to a free enemy in the same update");
Fresh(); scene = new[] { N(1, 10) }; Tick(1);
scene = new[] { N(1, 10, suppressed: true) }; Tick();
Check(!aim.Enabled && aim.Target == -1, "G18 the only swallowed enemy turns the marker off");
scene = new[] { N(1, 10) }; Tick();
Check(!aim.Enabled && aim.Target == -1, "G18 spitting it does not re-arm a normal marker");
Tick(1);
Check(aim.Enabled && aim.Target == 1, "G18 the same enemy is lockable again on the next tap");
Fresh(); scene = new[] { N(0, 0), N(1, 100, suppressed: true), N(2, 200) }; Tick(1);
Check(aim.Target == 0, "G18 setup: the free enemy at the fighter is the lock");
Tick(); Tick(4); Check(aim.Target == 2, "G18 right skips the swallowed enemy");
Fresh(); scene = new[] { N(0, 0), N(1, 100, suppressed: true), N(2, 200) }; Tick(1);
Tick(); Tick(2); Check(aim.Target == 2, "G18 left wraps past the swallowed enemy");
Fresh(); scene = new[] { N(0, 100), N(1, 50, priority: 2, suppressed: true) }; Tick(1);
Check(aim.Target == 0, "G18 a nearer swallowed boss does not win the tap");
Fresh(); scene = new[] { N(1, 10) }; Tick(1);
scene[0] = N(1, -100, valid: false, suppressed: false); Tick();
Check(aim.Enabled && aim.Target == 1, "G18 invalid but not swallowed keeps the lock");
scene[0] = N(1, -100, valid: false, suppressed: true); Tick();
Check(!aim.Enabled && aim.Target == -1, "G18 swallowed and invalid drops the lock");
Fresh(); scene = new[] { V(0, 100) }; Step(1); Step();
scene[0] = V(0, 100, on: false, suppressed: true); Step();
Check(!aim.Enabled && aim.Target == -1, "G18 a swallowed off-screen lock is not remembered");
Fresh(); scene = new[] { V(0, 100), V(1, 300) }; Step(1); Step();
scene[0] = V(0, 100, on: false, suppressed: true); Step();
Check(aim.Enabled && aim.Target == 1 && Ring(), "G18 a swallowed off-screen lock succeeds; it is not remembered");
Fresh(); Assist(true); scene = new[] { V(0, 100) }; Step();
Check(aim.Enabled && aim.Target == 0 && Ring(), "G18 assist marks the only enemy");
scene = new[] { V(0, 100, suppressed: true) }; Step();
Check(aim.Enabled && aim.Target == -1, "G18 assist searches when the only enemy is swallowed");
scene = new[] { V(0, 100) }; Step();
Check(aim.Enabled && aim.Target == 0 && Ring(), "G18 assist marks the spat enemy as a new search");
Fresh(); Assist(true); scene = new[] { V(0, 50), V(1, 300) }; Step();
Check(aim.Target == 0, "G18 assist setup: nearest free enemy");
scene[0] = V(0, 50, suppressed: true); Step();
Check(aim.Enabled && aim.Target == 1, "G18 assist moves off the swallowed enemy");
scene[0] = V(0, 50); Step();
Check(aim.Target == 1, "G18 assist keeps the successor when the swallowed enemy returns");
Assist(false);
{
    var every = Enumerable.Range(0, 4).Select(_ => new AutoAimTargeting()).ToArray();
    var both = new[] { N(0, 100), N(1, 400) };
    for (int p = 0; p < 4; p++) every[p].Update(both, 2, 0, 0, 1, 1);
    var swallowed = new[] { N(0, 100, suppressed: true), N(1, 400) };
    for (int p = 0; p < 4; p++) every[p].Update(swallowed, 2, 0, 0, 1, 0);
    for (int p = 0; p < 4; p++) Check(every[p].Enabled && every[p].Target == 1, "G18 port " + p + " drops the swallowed enemy for the free one");
    var only = new[] { N(1, 400, suppressed: true) };
    for (int p = 0; p < 4; p++) every[p].Update(only, 1, 0, 0, 1, 0);
    for (int p = 0; p < 4; p++) Check(!every[p].Enabled && every[p].Target == -1, "G18 port " + p + " turns off when the last enemy is swallowed");
}
var pad = new GamepadSample { Connected = true, Buttons = GamepadButtons.DPadDown | GamepadButtons.DPadRight | GamepadButtons.DPadUp };
var before = GamepadMapping.ToMeleePad(pad);
Check(AutoAimButtons.Read(pad, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight) == 5, "digital aim controls");
Check(before.Buttons == GamepadMapping.ToMeleePad(pad).Buttons && before.Held(PadButton.DPadUp), "Melee input preserved");
Console.WriteLine($"{checks - failures}/{checks} PASS; {failures} FAIL; acquisition/succession/fallback contract");
Console.WriteLine(failures == 0 ? "TEST PASS" : "TEST FAIL");
return failures == 0 ? 0 : 1;
