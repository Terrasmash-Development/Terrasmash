// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// kirby-preload: the loader <see cref="KirbyPreload.Gate"/> calls on the live renderer. Banks go through
	/// EffectsRenderer.Preload (the same cache and [fx] line). Models go through CopyModel and ItemsArticles. Shapes go
	/// through the resolver, taken from those models when the load succeeded. Native hats are requested here and applied
	/// on <see cref="AfterStep"/> (between engine steps, after the Kirby exists). The hit bridge does not gate that call.
	/// </summary>
	static class KirbyPreloadHost
	{
		internal static readonly Loader Instance = new();

		static EngineSession _session;
		static int _spawns = -1, _preloaded = -1;

		internal static void Arm(GraphicsDevice gd, string dir) => FighterRenderer.ArmKirbyWarm(gd, dir);

		internal static void Take(ref double parse, ref double tex, ref int loaded) => FighterRenderer.TakeKirbyWarm(ref parse, ref tex, ref loaded);

		/// <summary>Mod unload: the next Kirby asks the DLL again.</summary>
		internal static void Forget()
		{
			_session = null;
			_spawns = -1;
			_preloaded = -1;
		}

		/// <summary>
		/// EngineDriver.AfterStep. The DLL loads copy hats only for Kirbys that already exist, and only between steps.
		/// FighterCreating runs before the spawn, so the creation hook only records the request; this applies it.
		/// A new session or spawn set asks again. The hit bridge's switch is passed through and ignored.
		/// </summary>
		internal static void AfterStep(Player p, EngineSession s)
		{
			if (s?.Mesh == null)
				return;
			if (!ReferenceEquals(_session, s) || _spawns != s.Spawns)
			{
				_session = s;
				_spawns = s.Spawns;
				_preloaded = -1;
			}
			int slots = KirbyPreload.KirbySlotMask(MeleeCore.MaxSlots, slot => Kind(s, slot));
			HitBridgeConfig cfg = HitBridgeConfig.Instance;
			bool bridge = cfg != null && cfg.EnableHitBridge;
			bool called = KirbyHatApply.Apply(slots, ref _preloaded, bridge, KirbyPreload.TakeNativeHats, SwallowSeamNative.PreloadCopies, out int rc);
			if (!called)
				return;
			uint mask = KirbyPreload.FighterCopyMask;
			string line = rc >= 0
				? $"[swallow] Kirby's copy hats loaded for kinds 0x{rc:X} (asked 0x{mask:X})"
				: $"[swallow] mtb_kirby_preload_copies: {SwallowSeamNative.Describe(rc)}";
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(line);
		}

		/// <summary>NpcGrab.TryFighter's read, without the grab seam: slot 0 when the local fighter is in, otherwise a live other slot.</summary>
		static int Kind(EngineSession s, int slot)
		{
			if (slot == 0)
				return s.HasFighter && !s.LocalDetached ? s.State.FighterKind : -1;
			return s.HasOther(slot) ? s.OtherStates[slot].FighterKind : -1;
		}

		internal sealed class Loader : KirbyPreload.ILoader
		{
			public void LoadBank(string stem) => EffectsRenderer.WarmCopyBank(stem);
			public void LoadModel(KirbyPreload.ManagedModel model) => FighterRenderer.WarmOneCopy(model);
			public void WarmResolvers() => FighterRenderer.WarmCopyShapes();
			public void LoadNativeHats(uint mask) => KirbyPreload.RequestNativeHats(mask);
		}
	}
}
