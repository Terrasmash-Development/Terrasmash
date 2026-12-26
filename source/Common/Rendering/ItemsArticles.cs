// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// The models of the items Peach's down-B pulls, for FighterRenderer (docs/ITEMS_TERRARIA.md "Ronda 3: objetos de Peach").
	/// FighterRenderer asks <see cref="Resolve"/> first for every item snapshot; null means "your own article lookup".
	///   - Common items (the pose header's art_source 1 = MTB_ART_ITCO, art_index = kind): Bob-omb (6), Mr. Saturn (7) and
	///     the Beam Sword (12) -> &lt;models&gt;\ItCo\ItCo_art{kind}.mtbm, converted from the user's own ItCo.dat.
	///   - The turnip (kind 99, PlPe art 1): Melee picks one of 8 faces when Peach pulls it (a texture frame of its state-0
	///     material animation); the engine publishes it (mtb_read_item_ext, MTB v2.20) and the face model is
	///     &lt;models&gt;\Pe\PlPe_art1_face{f}.mtbm. Without the export or the file: the plain article (face 0).
	/// <see cref="AdoptsOrphan"/>: an item nobody owns (Mr. Saturn walking, a dropped item: owner slot -1) or whose owner is
	/// not drawn is drawn in slot 0's pass, so it never disappears.
	/// The models live outside the mod (the user's own conversion); nothing of the game is packaged. Main thread only.
	/// </summary>
	public static class ItemsArticles
	{
		public const int ArtCommon = 1;           // MTB_ART_ITCO
		private const int ArtFighter = 0, TurnipArticle = 1, Faces = 8;
		private static readonly Dictionary<string, MtbmModel> Models = new(StringComparer.OrdinalIgnoreCase);
		private static readonly HashSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>The model for this item snapshot, or null to let the caller use its own lookup.</summary>
		public static MtbmModel Resolve(GraphicsDevice gd, string dir, int kind, uint uid, int artSource, int artIndex, string ownerCode)
		{
			if (gd == null || string.IsNullOrEmpty(dir))
				return null;
			if (artSource == ArtCommon && artIndex >= 0 && artIndex < 35)
				return Get(gd, Path.Combine(dir, "ItCo", $"ItCo_art{artIndex}.mtbm"), $"common item kind {kind}");
			if (artSource == ArtFighter && kind == NativeItems.KindTurnip && artIndex == TurnipArticle && ownerCode == "Pe")
			{
				int face = NativeItems.Variant(uid);
				if (face >= 0 && face < Faces)
					return Get(gd, Path.Combine(dir, "Pe", $"PlPe_art1_face{face}.mtbm"), $"turnip face {face}");
			}
			return null;
		}

		/// <summary>Hat articles are identified by item kind even when the pose has no x48_items article flag.</summary>
		public static MtbmModel ResolveKirbyCopy(GraphicsDevice gd, string dir, int kind)
		{
			string name = KirbyCopyArticles.ModelName(kind);
			return gd != null && !string.IsNullOrEmpty(dir) && name != null
				? Get(gd, Path.Combine(dir, "Kb", name + ".mtbm"), $"Kirby copy item kind {kind}") : null;
		}

		/// <summary>
		/// kirby-preload: the same cache as Get. Returns the model only when this call loaded it.
		/// A file that is not there is skipped and not recorded missing, so copying it in later still loads.
		/// </summary>
		public static MtbmModel WarmExisting(GraphicsDevice gd, string path, string what)
		{
			if (gd == null || string.IsNullOrEmpty(path) || Models.ContainsKey(path) || Missing.Contains(path) || !File.Exists(path))
				return null;
			return Get(gd, path, what);
		}

		public static IEnumerable<MtbmModel> KirbyModels()
		{
			foreach (var entry in Models)
				if (Path.GetFileName(entry.Key).StartsWith("PlKbCp", StringComparison.Ordinal)) yield return entry.Value;
		}

		public static void EvictKirbyCopies()
		{
			foreach (string path in new List<string>(Models.Keys))
				if (Path.GetFileName(path).StartsWith("PlKbCp", StringComparison.Ordinal))
				{
					Models[path]?.Dispose();
					Models.Remove(path);
				}
			Missing.RemoveWhere(path => Path.GetFileName(path).StartsWith("PlKbCp", StringComparison.Ordinal));
		}

		/// <summary>True when the pass of <paramref name="slot"/> should also draw an item owned by
		/// <paramref name="ownerSlot"/>: slot 0 adopts the items of nobody and of slots that are not drawn.</summary>
		public static bool AdoptsOrphan(int slot, int ownerSlot, Func<int, bool> slotDrawn)
		{
			if (slot != 0 || ownerSlot == 0)
				return false;
			if (ownerSlot < 0 || ownerSlot >= MeleeCore.MaxSlots)
				return true;
			return slotDrawn == null || !slotDrawn(ownerSlot);
		}

		private static MtbmModel Get(GraphicsDevice gd, string path, string what)
		{
			if (Models.TryGetValue(path, out MtbmModel m))
				return m;
			if (Missing.Contains(path))
				return null;
			if (!File.Exists(path))
			{
				Missing.Add(path);
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[3d] {what}: {path} is not converted (tools: ItemsConvert); not drawn in 3D");
				return null;
			}
			try
			{
				m = MtbmModel.Load(path, gd);
			}
			catch (Exception e)
			{
				Missing.Add(path);
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn($"[3d] {what}: could not read {path}: {e.Message}");
				return null;
			}
			if (m.Meshes == null || m.Meshes.Length == 0)
			{
				m.Dispose();
				Missing.Add(path);
				return null;
			}
			Models[path] = m;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[3d] {what}: {Path.GetFileName(path)}");
			return m;
		}

		/// <summary>Frees the models (the renderer's own release, or the mod unloading).</summary>
		public static void Release()
		{
			foreach (var m in Models.Values) m?.Dispose();
			Models.Clear();
			Missing.Clear();
		}
	}
}
