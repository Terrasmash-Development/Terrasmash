// SPDX-License-Identifier: GPL-3.0-or-later
namespace Terraria.ModLoader {
 public class Logger { public void Info(object message) {} }
 public class Mod { public Logger Logger { get; } = new(); }
 public static class ModContent { public static T GetInstance<T>() where T:class=>Cache<T>.Value; private static class Cache<T> where T:class{public static readonly T Value=(T)System.Activator.CreateInstance(typeof(T));} }
}
namespace Terraria.ModLoader.Config {
 public enum ConfigScope {ClientSide}
 public abstract class ModConfig {public abstract ConfigScope Mode {get;} public virtual void OnLoaded() {}}
 public class HeaderAttribute(string name):System.Attribute {}
 public class RangeAttribute(float min,float max):System.Attribute {}
 public class IncrementAttribute(float value):System.Attribute {}
}

namespace Terraria.GameContent.Creative {
 public class CreativePowerManager {public static CreativePowerManager Instance=new(); public T GetPower<T>() where T:new()=>Cache<T>.Value; private static class Cache<T> where T:new(){public static T Value=new();}}
 public static class CreativePowers {public class DifficultySliderPower {public float StrengthMultiplierToGiveNPCs=1;}}
}

namespace MeleeTerraria.Common.Engine {
 public class EngineSession { public bool[] Humans = new bool[4]; public bool IsHuman(int slot) => slot > 0 && slot < 4 && Humans[slot]; }
}

namespace MeleeTerraria { public class MeleeTerraria : Terraria.ModLoader.Mod {} }
