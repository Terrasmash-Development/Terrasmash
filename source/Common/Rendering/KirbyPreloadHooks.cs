// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// kirby-preload round 3: the production hooks the renderers call, small enough for the offline suite to drive.
	/// Creation is <see cref="FighterRenderer"/>'s FighterCreating path. Draw is the effects frame. ReplaceAssets is a new
	/// models folder. The native hats are applied between engine steps (<see cref="KirbyHatApply"/>), not by the hit bridge.
	/// </summary>
	public static class KirbyPreloadHooks
	{
		/// <summary>
		/// FighterCreating. <paramref name="kirby"/> false: Kirby left the resident set, so <paramref name="kirbyLeft"/> drops
		/// the resolver entries the models took with them. True: warm this creation.
		/// </summary>
		public static bool Creation(KirbyPreload.Gate gate, object assets, bool kirby, bool baseBankLoaded, bool swallowOn, bool copiesOn, KirbyPreload.ILoader loader, Action kirbyLeft)
		{
			if (gate == null)
				return false;
			if (!kirby)
			{
				kirbyLeft?.Invoke(); // kirby-preload-hook-left
				return gate.OnCreated(null, false, baseBankLoaded, swallowOn, copiesOn, loader);
			}
			return gate.OnCreated(assets, true, baseBankLoaded, swallowOn, copiesOn, loader); // kirby-preload-hook-create
		}

		/// <summary>The effects frame: the same gate the creation warmed, once the assets cache exists.</summary>
		public static bool Draw(KirbyPreload.Gate gate, object assets, bool kirbyBaseLoaded, bool baseBankLoaded, bool swallowOn, bool copiesOn, KirbyPreload.ILoader loader)
			=> gate != null && gate.OnFrame(assets, kirbyBaseLoaded, baseBankLoaded, swallowOn, copiesOn, loader); // kirby-preload-hook-draw

		/// <summary>
		/// ModelsDir changed (a real assets cache is being replaced). Evict the Kb/ models and the resolver, then drop the
		/// gate's warm bits so the next draw loads the new folder. The first cache (no previous one) only invalidates banks.
		/// </summary>
		public static void ReplaceAssets(KirbyPreload.Gate gate, object oldAssets, Action evictModels, Action clearShapes)
		{
			if (gate == null)
				return;
			if (oldAssets != null)
			{
				evictModels?.Invoke(); // kirby-preload-hook-evict
				clearShapes?.Invoke(); // kirby-preload-hook-shapes
			}
			gate.Invalidate(oldAssets);
		}
	}

	/// <summary>
	/// The native copy-hat preload, between steps, for the Kirbys that exist. <paramref name="hitBridgeOn"/> is the NPC hit
	/// bridge; it does not gate this. No Kirby: the pending request stays. The same slots with nothing newly due: no call.
	/// </summary>
	public static class KirbyHatApply
	{
		public static bool Apply(int kirbySlots, ref int preloadedSlots, bool hitBridgeOn, Func<uint> takeDue, Func<uint, int> preload, out int rc)
		{
			rc = 0;
			bool bridge = true; // kirby-preload-hook-bridge
			if (!bridge || kirbySlots == 0 || takeDue == null || preload == null)
				return false;
			uint due = takeDue(); // kirby-preload-hook-take
			if (kirbySlots == preloadedSlots && due == 0)
				return false;
			preloadedSlots = kirbySlots;
			rc = preload(KirbyPreload.FighterCopyMask); // kirby-preload-hook-native
			return true;
		}
	}
}
