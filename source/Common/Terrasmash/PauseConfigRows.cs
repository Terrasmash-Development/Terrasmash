// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The pause menu's option pages, bound to the real config pages (no copy of any setting): "Melee settings" lists the options of
	/// the "1. General - ..." pages (Aim, Camera, Character Select Screen, Controls, Hit Bridge, Volume; Cheats has its own entry) and,
	/// last, the "3. Experimental" page; "Cheats" lists General - Cheats. A row is a member the Mod Configuration screen shows (public,
	/// not [JsonIgnore], not Mode) that left / right can step: a bool, an enum, an integer or a number. Text (folders, file names, the fight song's file) stays on the
	/// Mod Configuration screen, and so does a [ReloadRequired] member. Changes go to a clone of the page
	/// (ConfigManager.GeneratePopulatedClone, what that screen edits) and <see cref="SaveAll"/> hands each clone to
	/// ModConfig.SaveChanges, the screen's own Save: the same values, the same file, the same OnChanged.
	/// </summary>
	internal sealed class PauseConfigRows : IPauseRows
	{
		private sealed class Row
		{
			public ModConfig Config;
			public MemberInfo Member;
			public Type Type;
			public string Header;
			public object Min, Max, Step;
		}

		private readonly List<Row> _rows = new();
		private readonly Dictionary<ModConfig, ModConfig> _pending = new();
		private readonly Action<string> _log;

		/// <summary>The pages of "Melee settings", in the order the Mod Configuration screen lists them (by name); the Experimental page is the last one.</summary>
		public static PauseConfigRows General(Action<string> log) => new(new ModConfig[]
		{
			ModContent.GetInstance<AimConfig>(), ModContent.GetInstance<CameraConfig>(), ModContent.GetInstance<CssConfig>(),
			ModContent.GetInstance<ControlsConfig>(), ModContent.GetInstance<HitBridgeConfig>(), ModContent.GetInstance<GeneralVolumeConfig>(),
			ModContent.GetInstance<ExperimentalConfig>(),
		}, headers: true, log);

		public static PauseConfigRows Cheats(Action<string> log) => new(new ModConfig[] { ModContent.GetInstance<CheatsConfig>() }, headers: false, log);

		private PauseConfigRows(IEnumerable<ModConfig> pages, bool headers, Action<string> log)
		{
			_log = log;
			foreach (ModConfig cfg in pages)
			{
				if (cfg == null)
					continue;
				List<Row> options = Options(cfg).ToList();
				if (options.Count == 0)
					continue;
				if (headers)
					_rows.Add(new Row { Config = cfg, Header = PageTitle(cfg) });
				_rows.AddRange(options);
			}
		}

		/// <summary>The rows that can be edited (headers aside).</summary>
		public int OptionCount => _rows.Count(r => r.Header == null);

		/// <summary>The members the Mod Configuration screen lists, in its order (fields, then properties), that left / right can step.</summary>
		private static IEnumerable<Row> Options(ModConfig cfg)
		{
			Type t = cfg.GetType();
			var members = t.GetFields(BindingFlags.Instance | BindingFlags.Public).Cast<MemberInfo>()
				.Concat(t.GetProperties(BindingFlags.Instance | BindingFlags.Public));
			foreach (MemberInfo m in members)
			{
				if (m.DeclaringType == typeof(ModConfig) || !typeof(ModConfig).IsAssignableFrom(m.DeclaringType))
					continue;
				if (m is PropertyInfo pi && (pi.Name == "Mode" || !pi.CanRead || !pi.CanWrite || pi.GetSetMethod() == null || pi.GetIndexParameters().Length > 0))
					continue;
				if (m is FieldInfo fi && (fi.IsInitOnly || fi.IsLiteral))
					continue;
				if (Attribute.IsDefined(m, typeof(JsonIgnoreAttribute)) || Attribute.IsDefined(m, typeof(ReloadRequiredAttribute)))
					continue;
				Type type = m is FieldInfo f ? f.FieldType : ((PropertyInfo)m).PropertyType;
				if (!PauseOptionValues.Editable(type))
					continue;
				var range = Attribute.GetCustomAttribute(m, typeof(RangeAttribute)) as RangeAttribute;
				var inc = Attribute.GetCustomAttribute(m, typeof(IncrementAttribute)) as IncrementAttribute;
				yield return new Row { Config = cfg, Member = m, Type = type, Min = range?.Min, Max = range?.Max, Step = inc?.Increment };
			}
		}

		private static string Prefix(ModConfig cfg) => $"Mods.{cfg.Mod?.Name ?? "MeleeTerraria"}.Configs.{cfg.Name}.";

		private static string Text(string key, string fallback)
		{
			try
			{
				return Language.Exists(key) ? Language.GetTextValue(key) : fallback;
			}
			catch (Exception)
			{
				return fallback;
			}
		}

		/// <summary>"1. General - Camera" becomes "Camera", "3. Experimental" becomes "Experimental" (PauseOptionValues.PageTitle).</summary>
		private static string PageTitle(ModConfig cfg) => PauseOptionValues.PageTitle(Text(Prefix(cfg) + "DisplayName", cfg.Name));

		/// <summary>"FollowBossWithAnchor" becomes "Follow Boss With Anchor" (only when the page has no label for it).</summary>
		private static string Words(string name)
		{
			var sb = new System.Text.StringBuilder();
			for (int i = 0; i < name.Length; i++)
			{
				if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
					sb.Append(' ');
				sb.Append(name[i]);
			}
			return sb.ToString();
		}

		private ModConfig Target(Row r) => _pending.TryGetValue(r.Config, out ModConfig p) ? p : r.Config;

		private static object Get(Row r, ModConfig target) => r.Member is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)r.Member).GetValue(target);

		private static void Set(Row r, ModConfig target, object value)
		{
			if (r.Member is FieldInfo f)
				f.SetValue(target, value);
			else
				((PropertyInfo)r.Member).SetValue(target, value);
		}

		private Row At(int row) => row >= 0 && row < _rows.Count ? _rows[row] : null;

		public int Count => _rows.Count;

		public bool IsHeader(int row) => At(row)?.Header != null;

		public string Label(int row)
		{
			Row r = At(row);
			if (r == null)
				return "";
			return r.Header ?? Text(Prefix(r.Config) + r.Member.Name + ".Label", Words(r.Member.Name));
		}

		public string Value(int row)
		{
			Row r = At(row);
			if (r == null || r.Header != null)
				return null;
			object v;
			try { v = Get(r, Target(r)); }
			catch (Exception) { return "?"; }
			if (v != null && r.Type.IsEnum)
				return Text($"Mods.{r.Config.Mod?.Name ?? "MeleeTerraria"}.Configs.{r.Type.Name}.{v}.Label", v.ToString());
			return PauseOptionValues.Format(v);
		}

		/// <summary>The option's tooltip from its page (its first paragraph), or a short line when it has none.</summary>
		public string Description(int row)
		{
			Row r = At(row);
			if (r == null || r.Header != null)
				return "";
			string tip = Text(Prefix(r.Config) + r.Member.Name + ".Tooltip", "");
			if (string.IsNullOrWhiteSpace(tip))
				return "Left / right: change.";
			string first = tip.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? tip;
			first = first.Replace('\n', ' ').Trim();
			if (r.Member.Name == nameof(ExperimentalConfig.TerrasmashCpuEnemies))
			{
				bool live = false;
				try { live = Get(r, Target(r)) is bool b && b; }
				catch (Exception) { live = false; }
				string notice = CpuEnemyPolicy.RestartNotice(live, CpuEnemySession.Captured, CpuEnemySession.Terrasmash);
				if (notice != null)
					return (first + " " + notice).Trim();
			}
			return first;
		}

		public bool Adjust(int row, int delta)
		{
			Row r = At(row);
			if (r == null || r.Header != null || delta == 0)
				return false;
			try
			{
				if (!_pending.TryGetValue(r.Config, out ModConfig pending))
				{
					pending = ConfigManager.GeneratePopulatedClone(r.Config);
					_pending[r.Config] = pending;
				}
				object before = Get(r, pending);
				object after = PauseOptionValues.Step(r.Type, before, delta, r.Min, r.Max, r.Step);
				if (Equals(before, after))
					return false;
				Set(r, pending, after);
				return true;
			}
			catch (Exception e)
			{
				_log?.Invoke($"[pause menu] {r.Config.Name}.{r.Member.Name} could not change: {e.Message}");
				return false;
			}
		}

		/// <summary>True while a page has changes that were not saved yet.</summary>
		public bool Dirty => _pending.Count > 0;

		/// <summary>
		/// Saves every changed page through ModConfig.SaveChanges (the Mod Configuration screen's Save: the file, then OnChanged).
		/// A page whose save is refused keeps its old values (nothing half-applied). Returns how many pages were saved.
		/// </summary>
		public int SaveAll(string why)
		{
			int saved = 0;
			foreach (KeyValuePair<ModConfig, ModConfig> kv in _pending.ToList())
			{
				try
				{
					string status = null;
					ConfigSaveResult result = kv.Key.SaveChanges(kv.Value, (text, _) => status = text, silent: true, broadcast: false);
					if (result == ConfigSaveResult.Success)
						saved++;
					_log?.Invoke($"[pause menu] {kv.Key.Name} saved ({why}): {result}{(string.IsNullOrEmpty(status) ? "" : " - " + status)}");
				}
				catch (Exception e)
				{
					_log?.Invoke($"[pause menu] {kv.Key.Name} could not be saved ({why}): {e.Message}");
				}
			}
			_pending.Clear();
			return saved;
		}

		/// <summary>Drops the unsaved changes (the world is gone).</summary>
		public void Discard() => _pending.Clear();
	}
}
