// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.Combat
{
    public sealed partial class AutoAimSystem : ModSystem
    {
        private static readonly AutoAimTargeting[] Ports = { new(), new(), new(), new() };
        private static readonly AimCandidate[] Candidates = new AimCandidate[200];
        private static readonly AimCandidate[] Facts = new AimCandidate[200];
        // Cache only within a host frame; pose/identity keys also prevent stale reuse between driver steps.
        private static readonly ulong[,] ObstacleFrame = new ulong[4, 200];
        private static readonly ulong[,] ObstacleGeneration = new ulong[4, 200];
        private static readonly Vector2[,] ObstacleFrom = new Vector2[4, 200], ObstacleTo = new Vector2[4, 200];
        private static readonly int[,] ObstacleCounts = new int[4, 200];
        private static ModKeybind _toggle, _left, _right;
        // The log line of a toggle that took effect ("P2 Auto Aim Assist Mode: ON"); {0} is the port number. The feet hint still shows it.
        // autoaim-self: the same for every change of the aim itself ("P2 Auto Aim: ON"), whatever caused it.
        private static Terraria.Localization.LocalizedText _modeOn, _modeOff, _aimOn, _aimOff;
        private static EngineSession _session;
        private static int _spawns = -1;
        private static EngineSession _failedSession;
        private static int _failedSpawns;
        internal static Action<string> Warn = message => ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn(message);
        private static readonly int[] Kinds = { -1, -1, -1, -1 };
        private static readonly int[] InputSources = { int.MinValue, int.MinValue, int.MinValue, int.MinValue };
        // R21 (review L1): a host pause (single-player focus loss or auto-pause: Main.DoUpdate returns before the players update; the
        // pause menu and the CSS, which stop the world through CanPauseGame) and the F8 cursor (EngineDriver.PreUpdate returns before
        // LocalPads.Feed) stop Prepare without any release. The first call after such a gap cancels every press in progress, as a gated
        // sample does. The clock is a harness seam only (it drives the fault-injection rows); no rule reads the time.
        internal static Func<long> Clock = () => Environment.TickCount64;
        // ANS R3: only a gap in which whole ticks went by without Prepare is such a pause (UpdateUI below counts every tick, paused or not).
        // A frame hitch (autosave, GC, a screenshot) runs every tick in order, only late: its samples are real, so nothing is cancelled and a
        // hold in progress keeps counting held updates (the hitch is one update of the second, never part of it).
        // autoaim-self (Sol review, the one Medium): ONE whole tick without Prepare is already a pause, however short. The old extra
        // "and longer than 250 ms" let a Down pressed before a quick pause menu and released while it was open come back as a tap, which
        // switched Auto Aim on (or off) on return, with no press the player made after the pause.
        private static long _uiTicks, _lastPrepareTicks = long.MinValue;
        /// <summary>ftCo_MS_Count: Melee's common actions end here; every fighter's specials (and the engine's article turn) start here.</summary>
        private const int SpecialActions = 341;

        public override void Load()
        {
            _toggle = KeybindLoader.RegisterKeybind(Mod, "MeleeAutoAim", Keys.O);
            _left = KeybindLoader.RegisterKeybind(Mod, "MeleeAimLeft", Keys.U);
            _right = KeybindLoader.RegisterKeybind(Mod, "MeleeAimRight", Keys.P);
            _modeOn = Mod.GetLocalization("AutoAimAssist.ModeOn", () => "P{0} Auto Aim Assist Mode: ON");
            _modeOff = Mod.GetLocalization("AutoAimAssist.ModeOff", () => "P{0} Auto Aim Assist Mode: OFF");
            _aimOn = Mod.GetLocalization("AutoAimAssist.AimOn", () => "P{0} Auto Aim: ON");
            _aimOff = Mod.GetLocalization("AutoAimAssist.AimOff", () => "P{0} Auto Aim: OFF");
        }
        public override void Unload() { _toggle = _left = _right = null; _modeOn = _modeOff = _aimOn = _aimOff = null; _failedSession = null; Reset(); ForgetAim(); }
        public override void OnWorldUnload() { _failedSession = null; Reset(); ForgetAim(); }
        // autoaim-self: every world starts with every port's aim OFF (the saved Auto Aim Assist Mode stays as it is); only a Down tap turns it on.
        private static void ForgetAim()
        {
            foreach (var p in Ports) p.Forget();
            Array.Clear(AimShown);
            Array.Clear(AimHintUpdates);
        }
        // Runs on every game tick, also while Terraria is paused (MeleeCursorSystem relies on the same: Main.UpdateUIStates, before the pause check);
        // Prepare runs only on ticks the players update.
        public override void UpdateUI(GameTime gameTime) => _uiTicks++;
        private static void Reset()
        {
            for (int slot = 0; slot < 4; slot++) { NativeAutoAim.Set(slot, false); NativeArticleTurn.Set(slot, false); }
            foreach (var p in Ports)
            {
                if (_session != null) p.SuspendInput();
                p.Reset(preserveInput: true);
            }
            ClearCpuFocus(); // cpu-focus phase A: a new session or creation holds no CPU focus
            Array.Fill(MarkTarget, -1);
            Array.Clear(MarkGeneration);
            Array.Clear(MarkArrival);
            Array.Clear(MarkFade);
            Array.Fill(MarkSlot, -1);
            Array.Fill(MarkRing, -1);
            Array.Clear(Gone);
            _arrivals = 0;
            Array.Clear(ObstacleGeneration);
            Array.Clear(HintUpdates);
            Array.Fill(Kinds, -1);
            Array.Fill(InputSources, int.MinValue);
            _session = null; _spawns = -1; _lastPrepareTicks = long.MinValue;
        }

        private static bool Key(ModKeybind bind, Keys fallback)
        {
            if (bind == null) return false;
            if (!MeleeControls.ControllersDirect && bind.Current) return true;
            var assigned = bind.GetAssignedKeys(InputMode.Keyboard);
            if (assigned == null || assigned.Count == 0) return Main.keyState.IsKeyDown(fallback);
            foreach (string key in assigned)
                if (Enum.TryParse<Keys>(key, out var parsed) && Main.keyState.IsKeyDown(parsed)) return true;
            return false;
        }

        /// <summary>Called by LocalPads.Feed immediately before either driver's step, including companions-only sessions.</summary>
        public static void Prepare(EngineSession s)
        {
            if (s == null || (_failedSession == s && _failedSpawns == s.Spawns)) return;
            try { PrepareCore(s); }
            catch (Exception e) { Disable(s, e); }
        }

        // Auto-aim is optional: a bad host entity must never prevent LocalPads from reaching the engine step.
        // Retry only for a new session/spawn set, and clear partially published native targets and markers.
        private static void Disable(EngineSession s, Exception error)
        {
            _failedSession = s; _failedSpawns = s?.Spawns ?? -1;
            try { Reset(); } catch (Exception) { _session = null; }
            try { Warn("[autoaim] disabled for this fighter session; gameplay continues: " + error); }
            catch (Exception) { } // A logger failure must not stop the fighter either.
        }

        private static void PrepareCore(EngineSession s)
        {
            if (s == null || s.Mesh == null || !NativeAutoAim.Available) return;
            if (_session != s || _spawns != s.Spawns) { Reset(); _session = s; _spawns = s.Spawns; }
            _cpuFocusStep++;
            _ = Clock(); // the harness' fault-injection seam (a throwing clock is an optional-subsystem failure); no rule reads the time
            bool skippedTicks = _lastPrepareTicks != long.MinValue && _uiTicks - _lastPrepareTicks > 1;
            if (skippedTicks) // autoaim-self-pause: any whole tick without Prepare, not only a long one
                foreach (var p in Ports) p.SuspendInput();
            _lastPrepareTicks = _uiTicks;
            // Boss Rush v2: the paused world of the original modes has no enemies, so the frozen clock switched the aim off; the boss
            // rush pauses the world too but fights bosses in it (BossFleeRules.AutoAimWorldGate).
            bool world = BossRush.AutoAimWorldGate.Allows(MatchEnvironmentSystem.TimeFrozen, BossRush.BossRushSystem.Running)
                && !Main.gameMenu && Main.netMode == NetmodeID.SinglePlayer;
            bool input = world && Main.hasFocus && Debug.LabSystem.AcceptsRealInput && !Debug.LabScript.Driving
                && !UI.Css.CssMatchStart.InputLocked && !MeleeCursorSystem.Active;
            int count = Math.Min(Main.maxNPCs, Candidates.Length);
            for (int i = 0; i < count; i++)
            {
                NPC n = Main.npc[i];
                bool away = SwallowedAway(n);
                bool valid = world && Generation(n) != 0 && n != null && n.active && !n.friendly && !n.townNPC && n.CanBeChasedBy();
                int priority = valid ? AutoAimNpcPriority.Get(n) : 0;
                bool alive = n != null && n.active && n.life > 0;
                Facts[i] = new AimCandidate(i, n?.Center.X ?? 0, n?.Center.Y ?? 0, priority, valid,
                    alive ? Generation(n) : 0, alive, onScreen: alive && OnScreen(n.Center, out _), suppressed: away);
            }
            var cfg = ModContent.GetInstance<EngineConfig>();
            // R21 turn wire: the user's "Turn Toward Target When Firing" (default on) with a DLL that has the turn (MTB v2.45).
            bool turnOption = ModContent.GetInstance<HitBridgeConfig>()?.TurnTowardTargetWhenFiring == true && NativeArticleTurn.Available;
            for (int slot = 0; slot < 4; slot++)
            {
                int port = HudSystem.PortOf(slot);
                if (HintUpdates[port] > 0) HintUpdates[port]--;
                if (AimHintUpdates[port] > 0) AimHintUpdates[port]--;
                var state = slot == 0 ? s.State : s.OtherStates[slot];
                // R29 (InteractionPolicy): a CPU fighter never aims at (or marks) an enemy.
                bool human = state.Exists != 0 && (slot == 0 ? !s.LocalDetached && s.HasFighter
                    : InteractionPolicyHost.MeetsNpcs(s, slot, InteractionPolicy.Operation.Aim));
                if (!human || Kinds[port] != state.CharKind)
                {
                    if (!human || Kinds[port] != -1) Ports[port].SuspendInput();
                    Ports[port].Reset(preserveInput: true); Kinds[port] = human ? state.CharKind : -1;
                }
                // R29: the engine's turn has no human mask of its own, so a CPU slot always gets 0.
                if (!human)
                {
                    // cpu-focus phase A: an authorized CPU of Terrasmash aims its lasers at the enemy it has focused; every other case keeps the zero.
                    bool cpuAim = PublishCpuAim(s, slot, in state, world, count, out float cpuX, out float cpuY);
                    NativeAutoAim.Set(slot, cpuAim, cpuX, cpuY);
                    NativeArticleTurn.Set(slot, false);
                    HintUpdates[port] = AimHintUpdates[port] = 0;
                    continue;
                }
                int buttons = 0;
                int controller = slot == 0 ? MeleeControls.LastControllerIndex : LocalPads.ControllerOfSlot(slot);
                int source = (MeleeControls.ControllersDirect ? controller + 1 : -1) * 4 + slot;
                if (InputSources[port] != int.MinValue && InputSources[port] != source) Ports[port].SuspendInput();
                InputSources[port] = source;
                bool portInput = input && (slot != 0 || !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput);
                if (MeleeControls.ControllersDirect)
                {
                    // A cached unfocused poll is neutral even if Main.hasFocus has already returned.
                    portInput &= MeleeGamepads.LastPollFocused;
                    if (controller >= 0)
                    {
                        var sample = MeleeGamepads.Get(controller);
                        portInput &= sample.Connected;
                        if (portInput) buttons = AutoAimButtons.Read(sample, cfg.AutoAimToggleButton, cfg.AutoAimLeftButton, cfg.AutoAimRightButton);
                    }
                }
                if (portInput && slot == 0)
                    buttons |= (Key(_toggle, Keys.O) ? 1 : 0) | (Key(_left, Keys.U) ? 2 : 0) | (Key(_right, Keys.P) ? 4 : 0);
                Vector2 centre = EngineDriver.UnitsToWorld(state.PosX, state.PosY + 6f);
                Vector2 feet = EngineDriver.UnitsToWorld(state.PosX, state.PosY);
                float facing = state.Facing < 0 ? -1 : 1;
                // R21: the toggle binding (D-pad Down, or O) is a tap on its release before one second, which the policy below sees
                // as bit 1, or one hold at one second that flips this port's saved Auto Aim Assist Mode (the release is then nothing).
                // autoaim-self: this per-update sync only restores the saved mode; it never arms the aim (only a tap or the hold does).
                Ports[port].SetAssist(AutoAimAssistPlayer.IsOn(port));
                var down = Ports[port].Down.Step((buttons & 1) != 0, portInput);
                buttons = buttons & ~1 | (down == AutoAimHold.Event.Tap ? 1 : 0);
                if (down == AutoAimHold.Event.Hold && AutoAimAssistPlayer.Toggle(port, out bool assist))
                {
                    Ports[port].SetAssist(assist, byHold: true);
                    HintOn[port] = assist; HintUpdates[port] = HintLength;
                    AnnounceMode(port, assist);
                }
                HintAt[port] = feet;
                // Marker acquisition, cycling and succession use host facts without FOV or LOS filters.
                // Range and finite coordinates remain local eligibility limits in the targeting policy.
                // U11: the pool is only what is on screen (the ring's own test); an off-screen lock is remembered, never aimed at.
                // G18: suppressed (inside a swallower, or in the egg) is dropped for this port and left out of the pool.
                for (int i = 0; i < count; i++) Candidates[i] = Facts[i];
                // Down releases only a ring Draw would paint (same predicate); otherwise the lock counts as unmarked.
                bool marked = world && RingVisible(Ports[port], out _);
                if (world && Ports[port].NeedsSelection(Facts, count, buttons, portInput, marked))
                {
                    // Only measure the winning category's above-feet group. Below-feet fallback needs no probes.
                    int category = -1;
                    for (int i = 0; i < count; i++)
                        if (AutoAimTargeting.Markable(Facts[i], centre.X, centre.Y)) category = Math.Max(category, Facts[i].Priority);
                    for (int i = 0; i < count; i++)
                    {
                        var n = Facts[i];
                        if (n.Priority != category || n.Y > feet.Y || !AutoAimTargeting.Markable(n, centre.X, centre.Y)) continue;
                        int obstacles = Obstacles(port, n, centre);
                        Candidates[i] = new AimCandidate(n.Id, n.X, n.Y, n.Priority, n.Valid, n.Generation, n.Alive, obstacles, n.OnScreen, n.Suppressed);
                    }
                }
                if (world && human) Ports[port].Update(Candidates, count, centre.X, centre.Y, facing, buttons, portInput, feet.Y, marked);
                else { Ports[port].SuspendInput(); Ports[port].Reset(preserveInput: true); }
                int target = Ports[port].Target;
                // Normal aim requires the CURRENT frontal half-plane; every emission requires original tile LOS.
                // Acquisition provenance never grants rear emission; identity and marker remain retained.
                // U11: a remembered off-screen lock is not an active target, so it is never aimed at.
                // R21 turn wire: in this port's Assist mode, with the turn option (and the v2.45 export) a target behind is aimed at too, but only while the fighter is
                // in a special action (motion id >= 341): that is where the engine turns the owner of an aim_kind article before aiming it.
                // An item thrown from a common action (Peach's turnip) keeps the front rule, so it is never sent backwards unturned.
                bool portTurn = turnOption && Ports[port].Assist;
                bool turn = portTurn && state.ActionState >= SpecialActions;
                bool aim = world && human && target >= 0 && target < count
                    && Candidates[target].Generation == Ports[port].TargetGeneration && Candidates[target].OnScreen
                    && (AutoAimTargeting.InView(Candidates[target], centre.X, centre.Y, facing)
                        || turn && AutoAimTargeting.Eligible(Candidates[target], centre.X, centre.Y))
                    && Collision.CanHitLine(centre, 1, 1, Main.npc[target].position, Main.npc[target].width, Main.npc[target].height);
                Vector2 point = aim ? Main.npc[target].Center : Vector2.Zero;
                float aimX = (point.X - s.Mesh.OriginPxX) / MeleeUnits.ToPixels;
                float aimY = (s.Mesh.OriginPxY - point.Y) / MeleeUnits.ToPixels;
                aim &= float.IsFinite(aimX) && float.IsFinite(aimY);
                NativeAutoAim.Set(slot, aim, aim ? aimX : 0, aim ? aimY : 0);
                // Sent before every step, like the aim: a creation or reset that clears it in the engine gets it back before the next step.
                NativeArticleTurn.Set(slot, aim && portTurn);
                // autoaim-self: any change of this port's aim (ON: armed or marking; OFF), by a tap or by itself, gets the notice.
                // Only on updates the aim really ran (a closed world or a missing fighter suspends it; the next real update decides).
                if (world) NoteAim(port, Ports[port].Enabled);
            }
            // Record every update, even without drawing; simultaneous arrivals break ties by port.
            for (int port = 0; port < 4; port++) RecordMark(port);
        }

        // Count occupied solid tile cells along the centre-to-centre grid ray, including slopes/half blocks.
        // LOS is the engine's authoritative clear/blocked test; this count only ranks blocked marker choices.
        // <= 146 visited cells for the 1600px eligibility radius; hard cap also protects malformed coordinates.
        private static int Obstacles(int port, in AimCandidate n, Vector2 from)
        {
            Vector2 to = new(n.X, n.Y);
            if (ObstacleGeneration[port, n.Id] == n.Generation && ObstacleFrame[port, n.Id] == Main.GameUpdateCount
                && ObstacleFrom[port, n.Id].X == from.X && ObstacleFrom[port, n.Id].Y == from.Y
                && ObstacleTo[port, n.Id].X == to.X && ObstacleTo[port, n.Id].Y == to.Y)
                return ObstacleCounts[port, n.Id];
            NPC npc = Main.npc[n.Id];
            int result = 0;
            if (!Collision.CanHitLine(from, 1, 1, npc.position, npc.width, npc.height))
            {
                int x = (int)MathF.Floor(from.X / 16f), y = (int)MathF.Floor(from.Y / 16f);
                int endX = (int)MathF.Floor(to.X / 16f), endY = (int)MathF.Floor(to.Y / 16f);
                float dx = to.X - from.X, dy = to.Y - from.Y;
                int sx = Math.Sign(dx), sy = Math.Sign(dy);
                float stepX = sx == 0 ? float.PositiveInfinity : 16f / MathF.Abs(dx);
                float stepY = sy == 0 ? float.PositiveInfinity : 16f / MathF.Abs(dy);
                float nextX = sx == 0 ? float.PositiveInfinity : ((sx > 0 ? (x + 1) * 16f : x * 16f) - from.X) / dx;
                float nextY = sy == 0 ? float.PositiveInfinity : ((sy > 0 ? (y + 1) * 16f : y * 16f) - from.Y) / dy;
                for (int visited = 0; visited < 146; visited++)
                {
                    if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) result++;
                    else
                    {
                        Tile tile = Main.tile[x, y];
                        if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]) result++;
                    }
                    if (x == endX && y == endY) break;
                    if (nextX < nextY) { x += sx; nextX += stepX; }
                    else if (nextY < nextX) { y += sy; nextY += stepY; }
                    else { x += sx; y += sy; nextX += stepX; nextY += stepY; }
                }
                // Engine LOS may block at a boundary not crossed by the centre ray: still rank it as obstructed.
                result = Math.Max(1, result);
            }
            ObstacleFrame[port, n.Id] = Main.GameUpdateCount;
            ObstacleGeneration[port, n.Id] = n.Generation;
            ObstacleFrom[port, n.Id] = from; ObstacleTo[port, n.Id] = to;
            ObstacleCounts[port, n.Id] = result;
            return result;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            // World target markers stay underneath Terraria and Melee interface layers.
            layers.Insert(0, new LegacyGameInterfaceLayer("MeleeTerraria: Auto Aim", Draw, InterfaceScaleType.None));
        }
        // U20 drawing state only (who is marked stays in Ports): arrival order, vanilla fade-in, slot and ring position per port.
        // U20b: two rings of two markers each. Slots 0 and 1 share the inner ring, 2 and 3 the outer one; even slots sit on
        // Terraria's own angles and odd slots 60 degrees round, between them, so both rings line up radially.
        private static readonly int[] MarkTarget = { -1, -1, -1, -1 };
        private static readonly ulong[] MarkGeneration = new ulong[4];
        private static readonly long[] MarkArrival = new long[4];
        private static readonly float[] MarkFade = new float[4];
        private static readonly int[] MarkSlot = { -1, -1, -1, -1 };
        private static readonly float[] MarkRing = { -1, -1, -1, -1 };
        private static long _arrivals;
        // The outer ring sits this many world px per arrow scale outside the inner one (two U20 layers: the yellow ring of the
        // user's sketch). Arrows on the same angle keep 20 px of the 12 px frame clear, about the inner ring's arrow-to-arrow spacing.
        private const float RingStep = 32f;
        // U20b fade-out: a painted marker that is let go (Down, Left/Right, its enemy lost) fades where it was, as vanilla's
        // lock-on does (LockOnHelper._drawProgress -0.1 per drawn frame, same alpha and size as the fade-in), and keeps its slot
        // until it is gone. 8 entries: two per port; a ninth replaces the most faded one.
        private struct Fading { public int Port, Target, Slot, Size; public ulong Generation; public float Fade, Ring; public Vector2 At; }
        private static readonly Fading[] Gone = new Fading[8];

        private static void RecordMark(int port)
        {
            var p = Ports[port];
            int target = p.Enabled ? p.Target : -1;
            if (target != MarkTarget[port] || p.TargetGeneration != MarkGeneration[port])
            {
                int old = MarkTarget[port];
                // G18: a swallowed enemy's ring is dropped at once. A fade would follow the NPC onto Kirby, Yoshi or the egg.
                if (old >= 0 && MarkSlot[port] >= 0 && MarkFade[port] > 0
                    && Generation(Main.npc[old]) == MarkGeneration[port]
                    && !SwallowedAway(Main.npc[old]))
                {
                    int g = 0;
                    for (int i = 1; i < Gone.Length; i++) if (Gone[i].Fade < Gone[g].Fade) g = i;
                    Gone[g] = new Fading { Port = port, Target = old, Generation = MarkGeneration[port], Fade = MarkFade[port], Slot = MarkSlot[port],
                        Ring = MarkRing[port], At = Main.npc[old].Center, Size = Math.Max(Main.npc[old].width, Main.npc[old].height) + 20 };
                }
                // A new lock arrives last on its enemy and fades in like vanilla.
                MarkTarget[port] = target; MarkGeneration[port] = p.TargetGeneration;
                MarkArrival[port] = ++_arrivals; MarkFade[port] = 0; MarkSlot[port] = -1; MarkRing[port] = -1;
                // Marking again an enemy whose marker of this port is still fading takes it back where it is: vanilla's progress
                // turns round instead of starting over, so a quick off/on or A-B-A never moves it.
                for (int g = 0; g < Gone.Length; g++)
                    if (Gone[g].Fade > 0 && Gone[g].Port == port && Gone[g].Target == target && Gone[g].Generation == p.TargetGeneration)
                    {
                        MarkFade[port] = Gone[g].Fade; MarkSlot[port] = Gone[g].Slot; MarkRing[port] = Gone[g].Ring;
                        Gone[g].Fade = 0;
                    }
            }
        }

        private static bool Draw()
        {
            try { return DrawCore(); }
            catch (Exception e) { Disable(_session, e); return true; }
        }

        private static bool DrawCore()
        {
            if (!EngineConfig.Enabled || _session?.Ready != true || Main.gameMenu || Main.hideUI
                || !BossRush.AutoAimWorldGate.Allows(MatchEnvironmentSystem.TimeFrozen, BossRush.BossRushSystem.Running) || EngineDriver.Session != _session) return true;
            // R21: the mode's hint shows even with the marker hidden by the config.
            DrawHints();
            if (!ModContent.GetInstance<EngineConfig>().ShowAutoAimMarker) return true;
            Span<bool> shown = stackalloc bool[4];
            Span<Vector2> at = stackalloc Vector2[4];
            Span<int> order = stackalloc int[4];
            for (int port = 0; port < 4; port++)
            {
                var p = Ports[port];
                shown[port] = RingVisible(p, out at[port]);
                // Vanilla LockOnHelper._drawProgress: +/-0.1 per drawn frame.
                MarkFade[port] = MathHelper.Clamp(MarkFade[port] + (shown[port] ? 0.1f : -0.1f), 0f, 1f);
                int slot = port;
                while (slot > 0 && MarkArrival[order[slot - 1]] > MarkArrival[port]) { order[slot] = order[slot - 1]; slot--; }
                order[slot] = port;
            }
            // Fading markers: -0.1 per drawn frame like vanilla, following their enemy while it is still the same one.
            for (int g = 0; g < Gone.Length; g++)
            {
                if (Gone[g].Fade <= 0) continue;
                Gone[g].Fade = MathHelper.Clamp(Gone[g].Fade - 0.1f, 0f, 1f);
                NPC n = Main.npc[Gone[g].Target];
                if (Generation(n) == Gone[g].Generation)
                {
                    if (SwallowedAway(n)) { Gone[g].Fade = 0; continue; }
                    Gone[g].At = n.Center; Gone[g].Size = Math.Max(n.width, n.height) + 20;
                }
            }
            // U20b: each new lock, in arrival order, takes the first free slot on its enemy (inner ring first, Terraria's own angles
            // before the 60-degree ones). A lock that stays keeps its slot, so a held marker never jumps when another one lets go;
            // one that goes off screen keeps it too and comes back in the same place. A fading marker holds its slot until it is gone.
            for (int i = 0; i < 4; i++)
            {
                int port = order[i];
                if (!shown[port] || MarkSlot[port] >= 0) continue;
                int taken = 0;
                for (int other = 0; other < 4; other++)
                    if (SameMark(other, port, shown) && MarkSlot[other] >= 0) taken |= 1 << MarkSlot[other];
                for (int g = 0; g < Gone.Length; g++)
                    if (Fades(g, port)) taken |= 1 << Gone[g].Slot;
                int slot = 0;
                while ((taken & 1 << slot) != 0) slot++;
                MarkSlot[port] = slot;
            }
            // Only an inner ring left completely empty is closed: the outer pair moves in on its own angles (slot 2 -> 0, 3 -> 1).
            Span<bool> inward = stackalloc bool[4];
            for (int port = 0; port < 4; port++)
            {
                inward[port] = shown[port] && MarkSlot[port] >= 2;
                for (int other = 0; other < 4 && inward[port]; other++)
                    if (SameMark(other, port, shown) && MarkSlot[other] < 2) inward[port] = false;
                for (int g = 0; g < Gone.Length && inward[port]; g++)
                    if (Fades(g, port) && Gone[g].Slot < 2) inward[port] = false;
            }
            for (int port = 0; port < 4; port++) if (inward[port]) MarkSlot[port] -= 2;
            // That move is a radial slide at the fade rate (0.1 ring per frame, ~1/6 s). Inner ring first, so an outer marker
            // stays at least one ring outside the marker on its angles while that one is still sliding in.
            for (int ring = 0; ring < 2; ring++)
                for (int port = 0; port < 4; port++)
                {
                    if (!shown[port] || MarkSlot[port] / 2 != ring) continue;
                    float floor = ring;
                    for (int other = 0; other < 4 && ring == 1; other++)
                        if (SameMark(other, port, shown) && MarkSlot[other] == MarkSlot[port] - 2) floor = Math.Max(floor, MarkRing[other] + 1);
                    for (int g = 0; g < Gone.Length && ring == 1; g++)
                        if (Fades(g, port) && Gone[g].Slot == MarkSlot[port] - 2) floor = Math.Max(floor, Gone[g].Ring + 1);
                    MarkRing[port] = Math.Max(floor, MarkRing[port] < 0 ? floor : MarkRing[port] - 0.1f);
                }
            for (int g = 0; g < Gone.Length; g++)
                if (Gone[g].Fade > 0 && OnScreen(Gone[g].At, out Vector2 spot))
                    DrawLockOn(spot, Gone[g].Size, LockOnTint(Gone[g].Port), Gone[g].Fade, Gone[g].Ring, Gone[g].Slot % 2);
            for (int i = 0; i < 4; i++)
            {
                int port = order[i];
                if (shown[port])
                {
                    NPC n = Main.npc[Ports[port].Target];
                    DrawLockOn(at[port], Math.Max(n.width, n.height) + 20, LockOnTint(port), MarkFade[port], MarkRing[port], MarkSlot[port] % 2);
                }
            }
            return true;
        }
        // Two painted locks on the same enemy (same NPC and generation).
        private static bool SameMark(int a, int b, ReadOnlySpan<bool> shown) => a != b && shown[a] && shown[b]
            && Ports[a].Target == Ports[b].Target && Ports[a].TargetGeneration == Ports[b].TargetGeneration;
        // A marker still fading on this port's enemy.
        private static bool Fades(int g, int port) => Gone[g].Fade > 0 && Gone[g].Target == Ports[port].Target
            && Gone[g].Generation == Ports[port].TargetGeneration;
        // One client.log line per toggle AutoAimAssistPlayer accepted. The feet hint is the on-screen notice; the chat stays quiet.
        private static void AnnounceMode(int port, bool on)
            => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[autoaim] " + (on ? _modeOn : _modeOff).Format(port + 1));
        // autoaim-self: the aim's own notice, the same kind as the mode's (the feet hint plus one client.log line, no chat), on every
        // change of a port's aim: a tap, the hold entering the mode, and the aim switching itself off (no enemy left outside the
        // mode, a KO or a new fighter ending a normal lock, leaving the mode with nothing marked). A world starts OFF and silent.
        private static readonly bool[] AimShown = new bool[4];
        private static void NoteAim(int port, bool on)
        {
            if (AimShown[port] == on) return;
            AimShown[port] = on;
            AimHintOn[port] = on; AimHintUpdates[port] = HintLength;
            ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[autoaim] " + (on ? _aimOn : _aimOff).Format(port + 1));
        }
        // R21: "P2 Auto Aim Assist Mode ON/OFF" for 1.5 s under the feet of the fighter that toggled it, in Terraria's border text
        // (the look of the anchor's release hint) tinted with the port's lock-on colour, the colour of Melee's P1-P4 name tags.
        // Review L2: no allocation per frame: the 8 texts are made once and measured once, drawn with DrawBorderStringFourWay.
        public const string HintText = "Auto Aim Assist Mode";
        /// <summary>autoaim-self: the aim's own feet hint ("P1 Auto Aim ON"), drawn like the mode's, on the line below it when both show.</summary>
        public const string AimHintText = "Auto Aim";
        private const int HintLength = 90;
        private static readonly int[] HintUpdates = new int[4], AimHintUpdates = new int[4];
        private static readonly bool[] HintOn = new bool[4], AimHintOn = new bool[4];
        private static readonly Vector2[] HintAt = new Vector2[4];
        private static readonly string[] HintTexts = HintTextsOfPorts(HintText), AimHintTexts = HintTextsOfPorts(AimHintText);
        private static readonly Vector2[] HintSizes = new Vector2[8], AimHintSizes = new Vector2[8];
        private static bool _hintMeasured;

        // Index port * 2 + (on ? 1 : 0).
        private static string[] HintTextsOfPorts(string what)
        {
            var texts = new string[8];
            for (int i = 0; i < texts.Length; i++) texts[i] = "P" + (i / 2 + 1) + " " + what + (i % 2 == 1 ? " ON" : " OFF");
            return texts;
        }

        private static void DrawHints()
        {
            for (int port = 0; port < 4; port++)
            {
                bool mode = HintUpdates[port] > 0, aim = AimHintUpdates[port] > 0;
                if (!mode && !aim) continue;
                var font = FontAssets.MouseText.Value;
                if (!_hintMeasured)
                {
                    for (int i = 0; i < HintTexts.Length; i++) HintSizes[i] = font.MeasureString(HintTexts[i]);
                    for (int i = 0; i < AimHintTexts.Length; i++) AimHintSizes[i] = font.MeasureString(AimHintTexts[i]);
                    _hintMeasured = true;
                }
                Vector2 at = Vector2.Transform(HintAt[port] - Main.screenPosition, Main.GameViewMatrix.TransformationMatrix) + new Vector2(0f, 10f);
                // Centred under the feet (the anchors 0.5, 0 of DrawBorderString), black border like it.
                if (mode)
                {
                    int text = port * 2 + (HintOn[port] ? 1 : 0);
                    Utils.DrawBorderStringFourWay(Main.spriteBatch, font, HintTexts[text], at.X, at.Y, LockOnTint(port), Color.Black,
                        new Vector2(HintSizes[text].X * 0.5f, 0f), 0.8f);
                    at.Y += HintSizes[text].Y * 0.8f;
                }
                if (aim)
                {
                    int text = port * 2 + (AimHintOn[port] ? 1 : 0);
                    Utils.DrawBorderStringFourWay(Main.spriteBatch, font, AimHintTexts[text], at.X, at.Y, LockOnTint(port), Color.Black,
                        new Vector2(AimHintSizes[text].X * 0.5f, 0f), 0.8f);
                }
            }
        }
        // Port identity stays visible in teams, as requested: P1 red, P2 blue, P4 green (the shades of the user's U20 reference
        // picture); P3 is the vanilla lock-on yellow itself, untinted.
        private static Color LockOnTint(int port) => port switch
        {
            0 => new Color(250, 60, 55), 1 => new Color(25, 75, 240), 3 => new Color(55, 230, 70), _ => Main.OurFavoriteColor
        };
        // Terraria's gamepad lock-on (LockOnHelper.Draw, the picked-target branch): its white LockOn_Cursor texture, colour maths,
        // pulse, spin, size and fade-in/out, with the tint in place of Main.OurFavoriteColor. Drawn in screen pixels around the ring's
        // own point, so world sizes are multiplied by the zoom the Game-scale vanilla layer would apply. size: max(width, height) + 20.
        private static void DrawLockOn(Vector2 at, int size, Color tint, float progress, float ring, int half)
        {
            Texture2D texture = TextureAssets.LockOnCursor.Value;
            Rectangle fill = new(0, 0, texture.Width, 12), outline = new(0, 16, texture.Width, 12);
            float pulse = 0.94f + (float)Math.Sin(Main.GlobalTimeWrappedHourly * MathHelper.TwoPi) * 0.06f;
            Color bright = tint; bright.A = 220; bright *= pulse;
            Color dim = tint.MultiplyRGBA(new Color(0.75f, 0.75f, 0.75f, 1f)); dim.A = 220; dim *= pulse;
            float arrow = size < 70 ? size / 70f : 1f, zoom = Main.GameViewMatrix.Zoom.X;
            float radius = size / 2 + ring * RingStep * arrow;
            Vector2 scale = new Vector2(0.58f, 1f) * arrow * (1f + progress) / 2f * zoom;
            for (int j = 0; j < 3; j++)
            {
                // Both rings spin in sync with vanilla; the second marker of a ring sits between the first one's arrows.
                float angle = MathHelper.TwoPi / 3f * j + Main.GlobalTimeWrappedHourly * MathHelper.TwoPi * 0.25f + half * MathHelper.Pi / 3f;
                Vector2 pos = at + new Vector2(0f, radius).RotatedBy(angle) * zoom;
                Main.spriteBatch.Draw(texture, pos, fill, bright * progress, angle + MathHelper.Pi, fill.Size() / 2f, scale, SpriteEffects.None, 0f);
                Main.spriteBatch.Draw(texture, pos, outline, dim * progress * progress, angle + MathHelper.Pi, outline.Size() / 2f, scale, SpriteEffects.None, 0f);
            }
        }
        // The ring's own condition: Draw paints exactly this for a lock and Prepare's Down releases only this (R25). A released
        // marker that is still fading out (Gone) is no lock: Down then marks, and takes it back if it marks that same enemy.
        private static bool RingVisible(AutoAimTargeting p, out Vector2 at)
        {
            at = default;
            int id = p.Target;
            if (!p.Enabled || id < 0 || id >= Main.maxNPCs || !Main.npc[id].CanBeChasedBy()) return false;
            NPC n = Main.npc[id];
            // G18: the swallow lands after Prepare (AfterEngineStep). Hide the ring on this draw, before the next Prepare drops the lock.
            if (SwallowedAway(n)) return false;
            // Defensive identity check: never paint a recycled NPC that no longer matches the lock.
            return Generation(n) == p.TargetGeneration && OnScreen(n.Center, out at);
        }

        // G18. Hidden inside Kirby or Yoshi, or drawn as Yoshi's egg. Grabbed, buried and the spit star stay lockable (Look.Normal / Buried).
        private static bool SwallowedAway(NPC n)
        {
            if (n == null || !n.active || !n.TryGetGlobalNPC<NpcGrabLease>(out var lease)) return false;
            NpcGrabLease.Look look = lease.View;
            return AutoAimTargeting.ExcludedFromLockOn(look == NpcGrabLease.Look.Hidden, look == NpcGrabLease.Look.Egg);
        }
        private static ulong Generation(NPC n) => n != null && n.active
            && n.TryGetGlobalNPC<AutoAimNpcIdentity>(out var identity) ? identity.Generation : 0;

        // The marker's screen test, shared by Draw, the Down decision and the U11 on-screen pool (last drawn camera).
        private static bool OnScreen(Vector2 world, out Vector2 at)
        {
            at = Vector2.Transform(world - Main.screenPosition, Main.GameViewMatrix.TransformationMatrix);
            return float.IsFinite(at.X) && float.IsFinite(at.Y)
                && at.X >= -40 && at.X <= Main.screenWidth + 40 && at.Y >= -40 && at.Y <= Main.screenHeight + 40;
        }
    }
}
