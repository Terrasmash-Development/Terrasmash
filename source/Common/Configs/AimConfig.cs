// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>All aim options. The per-port assist mode itself stays in the character save.</summary>
	public class AimConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;
		[DefaultValue(true)]
		public bool TurnTowardTargetWhenFiring = true;

		/// <summary>Show the compact target marker. Hiding it leaves projectile aiming enabled.</summary>
		[DefaultValue(true)]
		public bool ShowAutoAimMarker = true;

		[DefaultValue(GamepadButtons.DPadDown)]
		public GamepadButtons AutoAimToggleButton = GamepadButtons.DPadDown;

		[DefaultValue(GamepadButtons.DPadLeft)]
		public GamepadButtons AutoAimLeftButton = GamepadButtons.DPadLeft;

		[DefaultValue(GamepadButtons.DPadRight)]
		public GamepadButtons AutoAimRightButton = GamepadButtons.DPadRight;

		[JsonIgnore] public static readonly string[] MovedKeys = {
			nameof(TurnTowardTargetWhenFiring), nameof(ShowAutoAimMarker), nameof(AutoAimToggleButton), nameof(AutoAimLeftButton), nameof(AutoAimRightButton)
		};
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
		[JsonExtensionData] private Dictionary<string, JToken> _otherKeys;

		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			// Main layout 2 owned the marker: an omitted key means its saved default (true),
			// not the stale Engine value. Explicit Aim values always win.
			bool markerOnHitBridge = ConfigLegacyImport.Stamped("HitBridgeConfig", 2);
			if (ConfigLegacyImport.Take(this, nameof(AimConfig),
				("EngineConfig", markerOnHitBridge
					? new[] { nameof(AutoAimToggleButton), nameof(AutoAimLeftButton), nameof(AutoAimRightButton) }
					: new[] { nameof(ShowAutoAimMarker), nameof(AutoAimToggleButton), nameof(AutoAimLeftButton), nameof(AutoAimRightButton) }),
				("HitBridgeConfig", new[] { nameof(TurnTowardTargetWhenFiring), nameof(ShowAutoAimMarker) })))
				_layout = ConfigLegacyImport.Layout;
		}
	}
}
