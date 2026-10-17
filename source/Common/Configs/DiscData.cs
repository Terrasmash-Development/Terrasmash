// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// Reads one JSON file the converters write next to the pictures they already write.
	/// An explicit saved config wins: the lookup calls TerrasmashLocations.
	/// A missing or invalid file is remembered for the process
	/// and announced once. Nothing is thrown.
	/// </summary>
	public static class DiscData
	{
        sealed class Slot { public JsonDocument Doc; }
        static readonly System.Collections.Generic.Dictionary<string, Slot> _cache = new();
        static readonly object _gate = new();
        static bool _noted;

        public static string Folder(string bucket) => ResolveFolder(bucket);

		/// <summary>True when the file is there and parses. False is remembered so a frame does not try again.</summary>
		public static bool TryJson(string bucket, string file, out JsonElement root)
		{
			root = default;
			string key = bucket + "/" + file;
			lock (_gate)
			{
				if (_cache.TryGetValue(key, out Slot have))
				{
					if (have.Doc == null)
						return false;
					root = have.Doc.RootElement;
					return true;
				}
			}
			string path = null;
			JsonDocument doc = null;
			try
			{
				string dir = Folder(bucket);
				if (!string.IsNullOrWhiteSpace(dir))
					path = Path.Combine(dir, file);
				if (path != null && File.Exists(path))
					{
                        doc = JsonDocument.Parse(File.ReadAllText(path));
                        if (doc.RootElement.ValueKind != JsonValueKind.Object) { doc.Dispose(); doc = null; }
                    }
			}
			catch (Exception)
			{
				doc = null;
			}
			lock (_gate)
			{
				if (_cache.TryGetValue(key, out Slot have))
				{
					doc?.Dispose();
					if (have.Doc == null)
						return false;
					root = have.Doc.RootElement;
					return true;
				}
				_cache[key] = new Slot { Doc = doc };
			}
			if (doc == null)
			{
				NoteMissing(path ?? file);
				return false;
			}
			root = doc.RootElement;
			return true;
		}

        public static void NoteMissing(string path)
        {
            lock (_gate)
            {
                if (_noted) return;
                _noted = true;
            }
            try { FirstRunNotice.ShowSetup(path ?? ""); } catch (Exception) { }
        }

		public static bool Has(JsonElement root, params string[] path)
			=> Walk(root, path, out JsonElement cur) && cur.ValueKind != JsonValueKind.Null;

		public static float Num(JsonElement root, float missing, params string[] path)
			=> TryNum(root, out float v, path) ? v : missing;

		public static bool TryNum(JsonElement root, out float v, params string[] path)
		{
			v = 0f;
			if (!Walk(root, path, out JsonElement cur))
				return false;
			if (cur.ValueKind == JsonValueKind.Number && cur.TryGetSingle(out v) && float.IsFinite(v))
				return true;
			if (cur.ValueKind == JsonValueKind.Number && cur.TryGetDouble(out double d) && double.IsFinite(d))
			{
				v = (float)d;
                return float.IsFinite(v);
			}
			return false;
		}

		public static int Int(JsonElement root, int missing, params string[] path)
		{
			if (!Walk(root, path, out JsonElement cur) || cur.ValueKind != JsonValueKind.Number)
				return missing;
			if (cur.TryGetInt32(out int i))
				return i;
			if (cur.TryGetDouble(out double d) && d >= int.MinValue && d <= int.MaxValue)
				return (int)d;
			return missing;
		}

		/// <summary>A JSON array of numbers, or null when the key is absent.</summary>
		public static float[] Nums(JsonElement root, params string[] path)
		{
			if (!Walk(root, path, out JsonElement cur) || cur.ValueKind != JsonValueKind.Array)
				return null;
			if (cur.GetArrayLength() > 4096) return null;
            var a = new float[cur.GetArrayLength()];
			int i = 0;
			foreach (JsonElement e in cur.EnumerateArray())
			{
				if (e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out double d) || !double.IsFinite(d))
					return null;
				if (!float.IsFinite((float)d)) return null;
                a[i++] = (float)d;
				if (i > 4096)
					return null;
			}
			return a;
		}

		static bool Walk(JsonElement root, string[] path, out JsonElement cur)
		{
			cur = root;
			if (path == null)
				return false;
			foreach (string p in path)
			{
				if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(p, out cur))
					return false;
			}
			return true;
		}

		static string ResolveFolder(string bucket)
        {
            AssetsConfig cfg = AssetsConfig.Get;
            return bucket switch
            {
                "css" => TerrasmashLocations.Css(cfg?.ConvertedFilesFolder),
                "hud" => TerrasmashLocations.Hud(cfg?.ConvertedHudFolder),
                "results" => TerrasmashLocations.Results(cfg?.ConvertedResultsFolder),
                "sss" => TerrasmashLocations.StageSelect(cfg?.StageSelectFolder),
                "files" => TerrasmashLocations.Files(cfg?.MeleeFilesDir),
                _ => null,
            };
        }
    }
}
