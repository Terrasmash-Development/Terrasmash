// SPDX-License-Identifier: GPL-3.0-or-later
// Stand-ins for the few Terraria / tModLoader types the config classes touch (U04 synthetic test). The real sources of the config
// classes are compiled against them (config.csproj); what is faked here is only the host: Main, ModContent, ModConfig, the attributes.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Terraria
{
	public static class Main
	{
		public static string SavePath = "";
		public struct ModeData { public bool IsJourneyMode; }
		public static ModeData GameModeInfo;
		public static bool expertMode, masterMode;
	}
}

namespace Terraria.GameContent.Creative
{
	public class CreativePowerManager
	{
		public static CreativePowerManager Instance = new();
		public T GetPower<T>() where T : new() => Cache<T>.Value;
		private static class Cache<T> where T : new() { public static T Value = new(); }
	}

	public static class CreativePowers { public class DifficultySliderPower { public float StrengthMultiplierToGiveNPCs = 1; } }
}

namespace Terraria.ModLoader
{
	public class Logger { public static Action<object> Sink; public void Info(object message) => Sink?.Invoke(message); }

	public class Mod { public Logger Logger { get; } = new(); }

	/// <summary>The registry of the config instances the test host created (tModLoader keeps one live instance per config).</summary>
	public static class ModContent
	{
		public static readonly Dictionary<Type, object> Instances = new();
		public static T GetInstance<T>() where T : class => Instances.TryGetValue(typeof(T), out var o) ? (T)o : null;
	}
}

namespace Terraria.ModLoader.Config
{
	public enum ConfigScope { ClientSide, ServerSide }

	public abstract class ModConfig
	{
		[JsonIgnore] public abstract ConfigScope Mode { get; }
		[JsonIgnore] public string Name { get; set; }
		public virtual void OnLoaded() { }
		public virtual void OnChanged() { }
		public ModConfig Clone() => (ModConfig)MemberwiseClone();
	}

	[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
	public class HeaderAttribute : Attribute
	{
		public string Identifier;
		public HeaderAttribute(string identifier) { Identifier = identifier; }
	}

	[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
	public class RangeAttribute : Attribute
	{
		public object Min, Max;
		public RangeAttribute(float min, float max) { Min = min; Max = max; }
		public RangeAttribute(int min, int max) { Min = min; Max = max; }
	}

	[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
	public class IncrementAttribute : Attribute
	{
		public object Value;
		public IncrementAttribute(float value) { Value = value; }
		public IncrementAttribute(int value) { Value = value; }
	}
}

namespace MeleeTerraria
{
	public class MeleeTerraria : Terraria.ModLoader.Mod { }
}

namespace MeleeTerraria.Common.Camera
{
	// Copy of ViewportContract.cs's enum (that file pulls in the multiplayer code).
	public enum ViewportAspect { Widescreen16x9 = 0, Standard4x3 = 1 }
}

// The controller types EngineConfig's fields use (GamepadMapping.cs / GamepadSample.cs pull in the whole input code).
namespace MeleeTerraria.Common.Input
{
	public enum GameCubeButton { None, A, B, X, Y, Z, L, R, Start }
	public enum ControllerPreset { NintendoSwitch = 0, GameCubeDolphin = 1, Custom = 2, Xbox = 3 }

	[Flags]
	public enum GamepadButtons : ushort
	{
		None = 0, DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008, Start = 0x0010, Back = 0x0020,
		LeftStick = 0x0040, RightStick = 0x0080, LeftShoulder = 0x0100, RightShoulder = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000,
	}

	public struct ButtonMap
	{
		public GameCubeButton XboxA, XboxB, XboxX, XboxY, LeftBumper, RightBumper, LeftTriggerFull, RightTriggerFull, LeftStickClick, RightStickClick, Back, Start;
		public static ButtonMap For(ControllerPreset preset, in ButtonMap custom) => custom;
	}
}

// The air-jump refill (InfiniteAirJumps.cs) is compiled here. These stand in for the engine types that file names.
namespace MeleeTerraria.Common.Engine
{
	public sealed class EngineSession
	{
		public Action<string> Log = _ => { };
		public bool[] Humans = new bool[MeleeCore.MaxSlots];
		public bool IsHuman(int slot) => slot >= 0 && slot < Humans.Length && Humans[slot];
	}

	public static class AirJumpsNative
	{
		public static bool Bound = true;
		public static uint LastMask;
		public static bool TryBind() => Bound;
		public static int Set(uint mask) { LastMask = mask; return 0; }
	}

	public static class MeleeCore
	{
		public const int MaxSlots = 4;
		public static bool IsLoaded { get; set; }
		public static string Describe(int rc) => rc.ToString();
	}
}

namespace MeleeTerraria.Common.Terrasmash
{
	// TerrasmashMode and TerrasmashModes are the real ones (Common/Terrasmash/TerrasmashModes.cs: InfiniteAirJumps asks TerrasmashModes.TerrasmashOnlyAllowed)
	public static class TerrasmashSystem
	{
		public static TerrasmashMode Mode { get; set; } = TerrasmashMode.Terrasmash;
	}
}
