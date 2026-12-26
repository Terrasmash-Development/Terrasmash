// SPDX-License-Identifier: GPL-3.0-or-later
// padpause: Terraria, tModLoader and the mod's Terraria-bound types, as stand-ins, so the REAL GamepadCapture.cs and SmashPauseMenu.cs compile
// and run next to the real controller reader. Only what those two files (and the pause menu's Terraria-free closure) name is here.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Terraria
{
	public class Player
	{
		public bool active = true, dead, controlInv, releaseInventory = true;
		public int talkNPC = -1;
		private readonly Dictionary<Type, object> _mod = new();
		public T GetModPlayer<T>() where T : class, new()
		{
			if (!_mod.TryGetValue(typeof(T), out object m)) _mod[typeof(T)] = m = new T();
			return (T)m;
		}
	}

	public static class Main
	{
		public static bool dedServ, gameMenu, drawingPlayerChat, editSign, editChest, blockInput, hasFocus = true,
			ingameOptionsWindow, inFancyUI, playerInventory;
		public static uint GameUpdateCount;
		public static int netMode, screenWidth = 1920, screenHeight = 1080;
		public static string npcChatText;
		public static Player LocalPlayer = new();
		public static SpriteBatch spriteBatch = null;
	}

	public static class IngameOptions
	{
		public static int Opened, Closed;
		public static void Open() { if (!Main.ingameOptionsWindow) Opened++; Main.ingameOptionsWindow = true; }
		public static void Close() { if (Main.ingameOptionsWindow) Closed++; Main.ingameOptionsWindow = false; Main.playerInventory = true; }
	}

	public static class Utils
	{
		public static void DrawBorderString(SpriteBatch batch, string text, Vector2 pos, Color color, float scale = 1f, float anchorX = 0f, float anchorY = 0f) { }
	}
}

namespace Terraria.ID
{
	public static class NetmodeID { public const int SinglePlayer = 0; }
}

namespace Terraria.GameInput
{
	public enum InputMode { Keyboard, KeyboardUI, Mouse, XBoxGamepad, XBoxGamepadUI }

	public class TriggersSet
	{
		public readonly Dictionary<string, bool> KeyStatus = new() { ["MapFull"] = false, ["Inventory"] = false, ["Up"] = false, ["Down"] = false, ["Left"] = false, ["Right"] = false };
		public readonly Dictionary<string, InputMode> LatestInputMode = new();
		public bool UsedMovementKey;
		public bool MapFull => KeyStatus["MapFull"];
		public bool Inventory => KeyStatus["Inventory"];
	}

	public class TriggersPack
	{
		public TriggersSet Current = new(), Old = new(), JustPressed = new();

		/// <summary>TriggersPack.Reset: the old set is the last frame's, the new one starts empty.</summary>
		public void Reset() { Old = Current; Current = new TriggersSet(); }

		/// <summary>TriggersPack.Update: just pressed = down now and not down the frame before.</summary>
		public void Update()
		{
			JustPressed = new TriggersSet();
			foreach (var kv in Current.KeyStatus)
				JustPressed.KeyStatus[kv.Key] = kv.Value && !Old.KeyStatus[kv.Key];
		}
	}

	public class PlayerInputProfile { public float LeftThumbstickDeadzoneY = 0.3f; }

	public static class PlayerInput
	{
		public static TriggersPack Triggers = new();
		public static PlayerInputProfile CurrentProfile = new();
		public static Vector2 GamepadThumbstickLeft;
		public static InputMode CurrentInputMode;
	}

	public static class On_PlayerInput
	{
		public delegate bool orig_GamePadInput();
		public delegate bool hook_GamePadInput(orig_GamePadInput orig);
		private static hook_GamePadInput _hook;
		public static event hook_GamePadInput GamePadInput { add => _hook = value; remove => _hook = null; }
		public static bool Invoke(orig_GamePadInput orig) => _hook != null ? _hook(orig) : orig();
	}
}

namespace Terraria.UI
{
	public enum InterfaceScaleType { Game, UI }
	public delegate bool GameInterfaceDrawMethod();

	public class GameInterfaceLayer
	{
		public readonly string Name;
		public GameInterfaceLayer(string name) => Name = name;
	}

	public class LegacyGameInterfaceLayer : GameInterfaceLayer
	{
		public LegacyGameInterfaceLayer(string name, GameInterfaceDrawMethod draw, InterfaceScaleType scale) : base(name) { }
	}
}

namespace Terraria.ModLoader
{
	public class Logger { public void Info(object o) { } public void Warn(object o) { } }

	public static class ModContent
	{
		public static T GetInstance<T>() where T : class, new() => new T();
	}

	public class ModSystem
	{
		public virtual void Load() { }
		public virtual void Unload() { }
		public virtual void OnWorldLoad() { }
		public virtual void OnWorldUnload() { }
		public virtual void UpdateUI(GameTime gameTime) { }
		public virtual void ModifyInterfaceLayers(List<Terraria.UI.GameInterfaceLayer> layers) { }
	}

	public class ModPlayer
	{
		public Terraria.Player Player;
		public virtual void SetControls() { }
		public virtual void ProcessTriggers(Terraria.GameInput.TriggersSet triggersSet) { }
		public virtual void UpdateAutopause() { }
	}
}

namespace MeleeTerraria
{
	public class MeleeTerraria { public Terraria.ModLoader.Logger Logger = new(); }
}

namespace MeleeTerraria.Common.Configs
{
	public static class EngineConfig { public static bool Enabled => true; }
}

namespace MeleeTerraria.Common.Input
{
	public static class MeleeControls
	{
		public static bool ControllersDirect => true;
		public static int PreferredControllerIndex = 0;
		public static int LastControllerIndex => -1;
	}
}

namespace MeleeTerraria.Common.Engine
{
	public static class EngineDriver { public static bool CompanionsOnly => false; }

	public static class LocalPads
	{
		public static readonly global::MeleeTerraria.Common.Input.PadLinks Links = new();

		public static int StepTerrarianPad(global::MeleeTerraria.Common.Multiplayer.IMeleeMatchSetup setup, global::MeleeTerraria.Common.Terrasmash.TerrasmashMatchPlan plan,
			out global::MeleeTerraria.Common.Input.PadLinks.Change change, out int changed)
		{
			change = global::MeleeTerraria.Common.Input.PadLinks.Change.None;
			changed = 0;
			return -1;
		}

		public static int PartnerPadMask(global::MeleeTerraria.Common.Multiplayer.IMeleeMatchSetup setup, global::MeleeTerraria.Common.Terrasmash.TerrasmashMatchPlan plan) => 0;
	}
}

namespace MeleeTerraria.Common.Multiplayer
{
	/// <summary>What the real ControllerSlotsSystem and GamepadCapture ask of the match setup (the real one: cssslots tests it). Seats: the pad each port reads.</summary>
	public static class MeleeMatchSetup
	{
		public const int PortCount = 4;
		public static int[] Seats = { 0, -1, -1, -1 };
		public static IPortSlots Slots;
		public static IMeleeMatchSetup Current => null;
		public static void SeatPads(IMeleeMatchSetup setup, int preferred, int[] pads) => System.Array.Copy(Seats, pads, pads.Length);
		public static int ResolveLocalPad(IMeleeMatchSetup setup, int preferred) => Seats[0];

		public interface IPortSlots
		{
			long Version { get; }
			int IndexOf(int slot);
			long PlayerOf(int slot);
			object Save();
			void Load(object saved);
			void Assigned(int port, int index);
		}
	}
}

namespace MeleeTerraria.Common.Players
{
	public class MeleePlayer { public bool TerrarianSelected; }
}

namespace MeleeTerraria.Common.Systems
{
	public static class MatchModeSystem { public static bool MatchActive => true; }

	/// <summary>The fighter's lockout: the local player is the fighter; windows are the options window and the inventory.</summary>
	public static class TerrariaLockout
	{
		public static bool Fighter = true;
		public static bool Blocks(Terraria.Player p) => Fighter && p != null;
		public static bool Typing => Terraria.Main.drawingPlayerChat;
		public static bool HostWindowOpen(Terraria.Player p) => Terraria.Main.ingameOptionsWindow || Terraria.Main.playerInventory;
		public static void CloseHostWindows(Terraria.Player p) => Terraria.Main.playerInventory = false;
		public static void BlockProjectileInteractions() { }
		public static bool FromGamepad(string trigger)
			=> Terraria.GameInput.PlayerInput.Triggers.Current.LatestInputMode.TryGetValue(trigger, out Terraria.GameInput.InputMode m)
			   && (m == Terraria.GameInput.InputMode.XBoxGamepad || m == Terraria.GameInput.InputMode.XBoxGamepadUI);
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	public static class CssMatchStart
	{
		public static bool ScreenOpen => false;
		public static bool InputLocked => false;
		public static bool HudVisible => true;
	}

	public static class CssSystem
	{
		public static int Asked;
		public static bool CharacterScreenOpen => false;
		public static bool Open(string why) { Asked++; return false; }
	}
}

namespace MeleeTerraria.Common.UI.Results
{
	public static class ResultsSystem { public static bool Active => false; }
}

namespace MeleeTerraria.Common.Terrasmash
{
	public static class TerrasmashSystem { public static TerrasmashMatchPlan Plan => null; }

	public static class AnchorFlowSystem
	{
		public const string ReleaseHint = "Release the buttons to continue.";
		public static readonly FlowStub Flow = new();
		public sealed class FlowStub { public bool Busy => false; }
	}
}
