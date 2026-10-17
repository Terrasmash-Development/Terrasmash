// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// U04: the lossless move of saved options from the page that used to hold them to the page that holds them now.
	/// tModLoader keeps each config page in its own file (MeleeTerraria_&lt;Class&gt;.json) and drops any key it does not know,
	/// so an option that changes class would silently go back to its default. The page that receives options calls
	/// <see cref="Take"/> from its [OnDeserialized] callback, i.e. after EVERY load of the live page: the first one when the mod
	/// loads, and the ones tModLoader repeats from disk (ConfigManager.LoadAll when the player opens Singleplayer or the Mods
	/// menu, and the reload after a Save). Each time:
	///  - if the page's own file already holds the layout stamp (<see cref="LayoutKey"/>), the page has been saved by this layout
	///    and the old files are never read again, so a value the player restored to its default stays there;
	///  - otherwise it reads the OLD page's file as it is on disk (never writes it) and copies each listed key that file has,
	///    unless the page's own file already has that key (an explicit value on the new page always wins), and sets its stamp;
	///    the stamp is saved with the page, and from then on the file is the truth. Until the first save the import simply
	///    repeats and gives the same result, so the values survive every reload;
	///  - the pending copy the Mod Configuration screen edits (a clone, not the live page) never imports: Restore defaults on
	///    it must give defaults, and the stamp it carries (DefaultValueHandling.Include) survives that reset. (The clone that
	///    ConfigManager.Add makes for its reload check is taken before the page is registered, so it does import, harmlessly:
	///    nothing reads its values.)
	///  - the old page keeps the keys it no longer owns ([JsonExtensionData]) and writes them back unchanged when it is saved,
	///    so saving the old page never deletes what the new page has not saved yet.
	/// A missing, unreadable or malformed file imports nothing and never throws: the page keeps its defaults and the old
	/// file stays on disk as it was.
	/// </summary>
	public static class ConfigLegacyImport
	{
		/// <summary>The layout a page saves once it has taken its options from the old pages (U04, 2026-10-15).</summary>
		public const int Layout = 1;

		/// <summary>The name of the key every receiving page saves its layout stamp under.</summary>
		public const string LayoutKey = "LayoutVersion";

		private const string ModName = "MeleeTerraria";

		/// <summary>The folder of the config files; null = Terraria's own ModConfigs folder. The synthetic tests point it at copies.</summary>
		public static string FolderOverride;

		/// <summary>Where the import says what it did (client.log); the synthetic tests collect it. Returns false when the message could not be delivered.</summary>
		public static Func<string, bool> Log = DefaultLog;

		private static readonly HashSet<string> Told = new();

		/// <summary>The import populates the page it fills, and that populate runs the page's own [OnDeserialized] again: this stops the loop.</summary>
		[ThreadStatic] private static bool _importing;

		private static bool DefaultLog(string message)
		{
			try
			{
				// The pages load while the mod itself may not be registered yet: then nothing is said now and Say tries again at the
				// next load (tModLoader repeats it when Singleplayer opens), so the line reaches client.log either way.
				MeleeTerraria mod = ModContent.GetInstance<MeleeTerraria>();
				if (mod == null)
					return false;
				mod.Logger.Info(message);
				return true;
			}
			catch
			{
				return false;   // the log is a courtesy: a missing logger never stops a config from loading
			}
		}

		/// <summary>Says it once per session (the import repeats on every reload while the page is unsaved).</summary>
		public static void Say(string message)
		{
			if (Told.Add(message) && Log?.Invoke(message) == false)
				Told.Remove(message);   // not delivered: try again at the next load
		}

		/// <summary>Forgets what was said (the synthetic tests start many sessions in one process).</summary>
		public static void ForgetSaid() => Told.Clear();

		private static string PathOf(string config)
			=> System.IO.Path.Combine(FolderOverride ?? System.IO.Path.Combine(Main.SavePath, "ModConfigs"), ModName + "_" + config + ".json");

		/// <summary>The file's JSON object, or null when it is missing, unreadable or not an object.</summary>
		public static JObject Read(string config)
		{
			try
			{
				string path = PathOf(config);
				return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>True when the page's own file holds a layout stamp of this layout or a newer one.</summary>
		public static bool Stamped(string ownConfig, int layout = Layout)
		{
			JObject own = Read(ownConfig);
			return own != null && own.TryGetValue(LayoutKey, StringComparison.OrdinalIgnoreCase, out JToken stamp)
				&& stamp.Type == JTokenType.Integer && (long)stamp >= layout;
		}

		/// <summary>
		/// For a receiving page's [OnDeserialized]: takes the listed keys of the old pages into <paramref name="page"/> unless the
		/// page's own file is already stamped (see the class summary). Returns true when it ran, and the caller then sets its
		/// stamp field to <see cref="Layout"/> so the next Save writes it. Nothing is written here and nothing is thrown.
		/// </summary>
		public static bool Take<T>(T page, string ownConfig, params (string From, string[] Keys)[] sources) where T : ModConfig
			=> TakeVersion(page, ownConfig, Layout, sources);

		public static bool TakeVersion<T>(T page, string ownConfig, int layout, params (string From, string[] Keys)[] sources) where T : ModConfig
		{
			if (_importing)
				return false;
			try
			{
				// While the page itself loads, GetInstance is null: Mod.AddConfig registers the page (ContentInstance.Register) AFTER
				// ConfigManager.Add, and ModContent.Unload cleared the old session's pages (TypeCaching.Clear -> ContentInstance.Clear), so
				// the import always runs on a load. Once the page is registered, only the live page itself imports.
				T live = ModContent.GetInstance<T>();
				if (live != null && !ReferenceEquals(live, page))
					return false;   // the Mod Configuration screen's pending copy (or any other clone made later): never imports
				if (Stamped(ownConfig, layout))
					return false;
				_importing = true;
				foreach (var source in sources)
					Import(page, ownConfig, source.From, source.Keys);
				return true;
			}
			catch (Exception e)
			{
				Say($"[config] {ownConfig}: the import stopped ({e.GetType().Name}: {e.Message}); defaults stay and no file is changed");
				return false;
			}
			finally
			{
				_importing = false;
			}
		}

		/// <summary>
		/// Copies <paramref name="keys"/> from the old page <paramref name="fromConfig"/>'s file into <paramref name="target"/> (the new
		/// page <paramref name="ownConfig"/>), skipping the keys the new page's own file already has. Returns how many were taken.
		/// A key that cannot be read as the member's type is skipped (said in the log) and the others still go in.
		/// </summary>
		public static int Import(object target, string ownConfig, string fromConfig, params string[] keys)
		{
			int taken = 0;
			try
			{
				JObject old = Read(fromConfig);
				if (old == null)
					return 0;
				JObject own = Read(ownConfig);
				// Member lookup is case-insensitive in Newtonsoft's populate; the key tests match it so the two agree.
				var settings = new JsonSerializerSettings
				{
					ObjectCreationHandling = ObjectCreationHandling.Replace,   // a list replaces the default one, never adds to it
					NullValueHandling = NullValueHandling.Ignore,
				};
				foreach (string key in keys)
				{
					if (!old.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken value) || value == null || value.Type == JTokenType.Null)
						continue;
					if (own != null && own.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out _))
						continue;
					try
					{
						JsonConvert.PopulateObject(new JObject(new JProperty(key, value)).ToString(Formatting.None), target, settings);
						taken++;
					}
					catch (Exception e)
					{
						Say($"[config] {ownConfig}: the saved value of '{key}' in {fromConfig} could not be read ({e.GetType().Name}); it keeps its default and the old file is untouched");
					}
				}
				if (taken > 0)
					Say($"[config] {ownConfig}: took {taken} saved option(s) from {fromConfig}.json (U04 layout); the old file is not changed");
			}
			catch (Exception e)
			{
				Say($"[config] {ownConfig}: import from {fromConfig} stopped ({e.GetType().Name}: {e.Message}); defaults stay and no file is changed");
			}
			return taken;
		}
	}
}
