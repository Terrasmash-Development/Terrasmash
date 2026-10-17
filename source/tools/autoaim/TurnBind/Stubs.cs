// SPDX-License-Identifier: GPL-3.0-or-later
// Synthetic host for Native.ArticleTurn.cs: a fake "loaded DLL" (path + export table) and the mod logger it names.
namespace MeleeTerraria.Common.Engine
{
    public static class MeleeCore
    {
        public const int E_STATE = -1;
        public static string Loaded;
        public static readonly Dictionary<string, IntPtr> Exports = new();
        public static bool IsLoaded => Loaded != null;
        public static string LoadedPath => Loaded;
        internal static bool TryGetLoadedExport(string name, out IntPtr address)
        {
            address = IntPtr.Zero;
            return IsLoaded && Exports.TryGetValue(name, out address);
        }
    }
}
namespace Terraria.ModLoader { public static class ModContent { public static T GetInstance<T>() where T : class => null; } }
namespace MeleeTerraria
{
    public class MeleeTerraria { public Logger Logger = new(); }
    public class Logger { public void Info(string message) { } }
}
