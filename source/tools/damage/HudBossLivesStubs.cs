// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace Terraria.ModLoader
{
    public static class ModContent { public static T GetInstance<T>() where T : new() => new T(); }
}
namespace MeleeTerraria.Common.Engine
{
    public struct MtbFighterState { public int Exists, CharKind, FighterKind; public float Percent; }
    public sealed class SlotSpec { public bool Human; }
    public sealed class EngineSession
    {
        public bool LocalDetached, HasFighter = true;
        public MtbFighterState State;
        public readonly SlotSpec[] Specs = new SlotSpec[4];
        public SlotSpec OtherSpec(int slot) => Specs[slot];
    }
    public static class MeleeCore
    {
        public static readonly MtbFighterState[] States = new MtbFighterState[4];
        public static bool Hidden(int slot) => false;
        public static int ReadStateSlot(int slot, out MtbFighterState state)
        {
            state = States[slot];
            return state.Exists != 0 ? 0 : -1;
        }
    }
}
namespace MeleeTerraria.Common.Modes
{
    public enum MatchRules { Smash, Stamina }
    public sealed class ModesConfig { public int TimeLimitSeconds; }
    public static class MeleeModes { public static int CarriedSlots; public static MatchRules AppliedRules; }
    public static class MeleeModesNative
    {
        public struct MtbSlotMatch { public int HpLeft, DamageInt, StocksLeft, PlayerState, FlagsB2, StaminaDead; }
        public static readonly MtbSlotMatch[] Matches = new MtbSlotMatch[4];
        public static readonly bool[] HasMatch = new bool[4];
        public static bool TryBind() => true;
        public static int ReadSlotMatch(int slot, out MtbSlotMatch m)
        {
            m = Matches[slot];
            return HasMatch[slot] ? 0 : -1;
        }
    }
}
namespace MeleeTerraria.Common.Terrasmash
{
    public enum TerrasmashMode { Stock, Stamina, BossRush, Time }
    public sealed class TerrasmashMatchPlan { public TerrasmashMode Mode; }
    public static class TerrasmashSystem { public static TerrasmashMode Mode; public static TerrasmashMatchPlan Plan; }
}
namespace MeleeTerraria.Common.BossRush
{
    public static class BossRushSystem
    {
        public static bool StaminaMode;
        public static readonly int[] Lives = new int[4];
        public static int LivesOf(int slot) => Lives[slot];
    }
}
namespace MeleeTerraria.Common.UI.Results
{
    public static class ResultsSystem { public static bool SuddenDeathRunning => false; }
}
namespace MeleeTerraria.Common.UI.Hud
{
    public sealed class HudPlayer
    {
        public int Slot, CharKind, ActiveFighterKind, Costume, ColorIndex;
        public bool Stamina;
        public readonly HudDamagePanel Panel = new();
        public readonly HudStockRow Stocks = new();
    }
    public static partial class HudSystem
    {
        private static readonly SortedDictionary<int, HudPlayer> Players = new();
        private static readonly int[] LastState = { -1, -1, -1, -1 }, Ports = { 0, 3, 1, 2 };
        private static readonly HudClock Clock = new();
        private static readonly Random Rng = new(1);
        private static readonly (HudAnimTable[] NumAnims, int Unused) Layout = (Array.Empty<HudAnimTable>(), 0);
        private static bool _lastWasEngine, _newMatch = true, _creationPending;
        private static bool TimerRuns(EngineSession s) => false;
        private static void ArmTimer(EngineSession s) { }
        private static int PortOf(int slot) => Ports[slot];
        private static int Costume(int port, int kind) => 0;
        private static int ColorIndexOfSlot(int slot) => 0;
        private static bool[] FileHidden() => null;
        public static void NewMatch() => _newMatch = true;
        public static void Creating() => _creationPending = true;   // OnFighterCreating
        public static void Step(EngineSession s) => TickEngine(s);
        public static HudPlayer At(int slot) => Players.GetValueOrDefault(slot);
    }
}
