// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;

namespace Terraria
{
    public sealed class Player { public int whoAmI; }
    public static class Main { public const int myPlayer = 0; }
}
namespace MeleeTerraria.Common.Multiplayer
{
    public enum PortKind { Closed, Human, Cpu }
}
namespace MeleeTerraria.Common.Terrasmash
{
    using MeleeTerraria.Common.Multiplayer;
    public sealed class TerrasmashMatchPlan
    {
        public int[] CharKinds, Costumes = new int[4], TeamOf = new int[4];
        public PortKind[] Kinds;
        public bool Teams, Port0IsTerrarian;
    }
}
namespace MeleeTerraria.Common.Engine
{
    public struct MtbFighterState { public int Exists, FighterKind; }
    public sealed class EngineSession
    {
        public MtbFighterState State;
        public bool HasFighter = true, LocalDetached;
        public readonly MtbFighterState[] OtherStates = new MtbFighterState[4];
        public bool HasOther(int slot) => slot > 0 && OtherStates[slot].Exists != 0;
    }
    public static class EngineDriver { public static EngineSession Session; }
    public static class CpuDummies
    {
        public static readonly int[] Ports = { -1, 3, 0, 2 };
        public static int PortOfSlot(int slot) => Ports[slot];
    }
}
namespace MeleeTerraria.Common.Modes
{
    public static class MeleeModes { public static bool AnchorStamina => false; }
    public static class MeleeModesNative
    {
        public const int StateEliminated = 3;
        public struct MtbStagePoint { public int Id; public float X, Y; }
        public struct SlotMatch { public int PlayerState, StocksLeft, DamageInt, FlagsB2, HpLeft, StaminaDead, MatchOver; }
        public static readonly SlotMatch[] Matches = new SlotMatch[4];
        public static bool TryBind() => true;
        public static int ReadSlotMatch(int slot, out SlotMatch m)
        {
            m = Matches[slot];
            return 0;
        }
    }
    public static class MatchStatsNative
    {
        public struct SlotStats
        {
            public int Falls, SelfDestructs, MatchFrames, FrameCount, DamageGiven, DamageTaken, PeakDamage, DamageRecovered;
        }
        public static bool Available => false;
        public static bool TryBind() => false;
        public static int ReadSlotStats(int slot, out SlotStats stats) { stats = default; return -1; }
        public static int[] Kills(SlotStats stats) => new int[6];
    }
}
namespace MeleeTerraria.Common.UI.Results
{
    using Terraria;
    public static class CssMatchStart { public static bool HudVisible => true; }
    public static partial class ResultsSystem
    {
        private static readonly ResultsFlow Flow = new();
        private static readonly GameSpeedPacer Pacer = new();
        private static readonly MatchStatsTracker Tracker = new(), SuddenDeathTracker = new();
        private static readonly SuddenDeathRules SuddenDeath = new();
        private static readonly Random Rng = new(1);
        private static readonly int[] PortOfSlot = { -1, -1, -1, -1 }, LastForms = new int[4];
        private static readonly SlotObservation[] Obs = new SlotObservation[4];
        private static readonly EngineSlotStats[] Stats = new EngineSlotStats[4];
        private static readonly HashSet<int> LoggedSounds = new();
        private static TerrasmashMatchPlan _trackedPlan, _plan;
        private static int _localPort;
        private static bool _suddenDeathStarted, _matchEndFailed, _loggedNoStats, _suddenDeathSettled, SuddenDeathCreationPending;
        private static TerrasmashMatchPlan LivePlan() => _plan;
        private static void Log(string text) { }
        private static void BeginSignNow(MatchEndSign sign, string why) { }
        private static void BeginFailedEnd(string why) { }
        public static ResultPlayer[] Results() => BuildPlayers(_plan);
        public static ResultPlayer[] FlowPlayers() => Flow.Players;
        public static bool StartSuddenDeath() => SuddenDeath.Begin(Results(), Standings.Rules.Stock, false);
        public static void Step(TerrasmashMatchPlan plan, EngineSession session)
        {
            _plan = plan;
            EngineDriver.Session = session;
            AfterStep(new Player(), session);
        }
    }
}
