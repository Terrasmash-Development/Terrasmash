// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;

static partial class RenderViewTests
{
    public class Player
    {
        public int whoAmI => 0;
        public Vector2 Center => Vector2.Zero;
        public T GetModPlayer<T>() where T : new() => new T();
    }
    class MeleePlayer { public bool MeleeModeActive => true; }
    class MeleeTerraria { public MeleeTerraria Logger => this; public void Warn(string message) { } }
    record Color(int R, int G, int B);
    static class ModContent { public static T GetInstance<T>() where T : new() => new T(); }
    static class Main
    {
        public const int myPlayer = 0;
        public static void NewText(string msg, Color color) { }
    }
    static readonly HashSet<string> HostLogged = new(), Notified = new();
    static void Log(string msg) { }
    static string UnavailableReason(Player p) => null;
    static string TerrariaOwns(Player p) => null;
    record RenderView(Vector2 World);
    static RenderView held;
    static bool TryGetHeldFighterView(int slot, out RenderView v) => (v = held) != null;
    static class EngineDriver
    {
        public static bool Active(Player p) => Session != null;
        public static StateInfo Session;
    }
    record StateInfo(int ActionState) { public StateInfo State => this; }

    public static int Run()
    {
        var p = new Player();
        int failures = 0;
        void Check(string label, int? action, float? distance, bool show)
        {
            EngineDriver.Session = action.HasValue ? new StateInfo(action.Value) : null;
            held = distance.HasValue ? new RenderView(new Vector2(distance.Value, 0)) : null;
            if (DecideShows(p) != show) { failures++; Console.WriteLine(label); }
        }
        Check("cold", null, null, false);
        Check("entry", 322, null, false);
        Check("recreate", null, 64, true);
        Check("entry nearby", 322, 20, true);
        Check("teleport", null, 65, false);
        Check("entry far", 322, 100, false);
        Check("visible", 323, null, true);
        Check("engine hidden", 0, null, true);
        Console.WriteLine($"TEST {(failures == 0 ? "PASS" : "FAIL")} failures={failures}/8");
        return failures == 0 ? 0 : 1;
    }
}

class Program { static int Main() => RenderViewTests.Run(); }

// DecideShows only asks the notice whether to stay quiet: the real one (Common/Configs/FirstRunNotice.cs) needs the game.
namespace MeleeTerraria.Common.Configs { static class FirstRunNotice { public static bool IsPublishNotice(string text) => false; } }
