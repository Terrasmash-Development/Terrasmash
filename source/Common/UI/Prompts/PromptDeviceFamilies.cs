// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// The family of a real controller, from its identity (<see cref="PadIdentity"/>): vendor and product, so a Mayflash, HORI or PowerA pad is
	/// what it stands for. A controller whose identity is unknown is read by its id (<see cref="PromptFamilies.Classify"/>).
	/// </summary>
	public static class PromptDeviceFamilies
	{
		public static PromptFamily Of(in PadIdentity id, string deviceId)
		{
			if (!id.Known && !id.IsNintendo)
				return PromptFamilies.Classify(deviceId);
			if (id.IsGameCube)   // first: a GameCube-style Switch pad (PDP, PowerA) is both
				return PromptFamily.GameCube;
			if (id.IsNintendo)
				return PromptFamily.Switch;
			return id.RealVendorId == PromptFamilies.VendorSony ? PromptFamily.PlayStation : PromptFamily.Xbox;
		}

		/// <summary>
		/// <see cref="PromptFamilies.Choose"/> with the identity: a pick by hand (and Off) wins; no controller and the XInput route (Steam Input's
		/// pads among them) stay Xbox; Auto on the FNA route is the controller's own family.
		/// </summary>
		public static PromptFamily Choose(ButtonIconChoice choice, bool padConnected, bool xinputRoute, in PadIdentity id, string deviceId)
		{
			if (choice == ButtonIconChoice.Auto && padConnected && !xinputRoute)
				return Of(id, deviceId);
			return PromptFamilies.Choose(choice, padConnected, xinputRoute, null);
		}
	}
}
