// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.Localization;
using Terraria.UI;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Prompts;

namespace Microsoft.Xna.Framework
{
	public struct Vector2
	{
		public float X, Y;
		public Vector2(float x, float y) { X = x; Y = y; }
		public static Vector2 Zero => new Vector2(0f, 0f);
		public float LengthSquared() => X * X + Y * Y;
		public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.X - b.X, a.Y - b.Y);
	}

	public struct Color
	{
		public static Color White => new Color();
	}

	public struct Point
	{
		public int X, Y;
		public Point(int x, int y) { X = x; Y = y; }
	}

	public class GameTime { }

	public enum PlayerIndex { One, Two, Three, Four }
}

namespace Microsoft.Xna.Framework.Graphics
{
	public class SpriteBatch { }
}

namespace Microsoft.Xna.Framework.Input
{
	public enum Keys { None, X, Z, Space, LeftControl, Tab, LeftShift, I, K, J, L }

	public struct KeyboardState
	{
		public bool IsKeyDown(Keys key) => false;
	}

	public static class GamePad
	{
		public static Func<int, string> GuidOf = _ => "";

		public static string GetGUIDEXT(PlayerIndex player) => GuidOf((int)player) ?? "";
	}
}

namespace Terraria
{
	public class Entity { }

	public class Player : Entity
	{
		public int whoAmI;
		public bool dead;
		public Vector2 position;
		public int width, height;
	}

	public class Tile
	{
		public bool HasTile;
		public int TileType;
		public short TileFrameX, TileFrameY;
		public bool IsActuated;
	}

	public sealed class GameViewMatrixStub
	{
		public Vector2 Zoom = new Vector2(1f, 1f);
	}

	public static class Main
	{
		public static uint GameUpdateCount;
		public static bool dedServ;
		public static bool gameMenu, gamePaused, ingameOptionsWindow, inFancyUI, playerInventory;
		public static bool drawingPlayerChat, editSign, editChest, blockInput;
		public static bool hasFocus = true;
		public static int myPlayer, netMode;
		public static Player LocalPlayer = new Player { whoAmI = 0, width = 20, height = 42 };
		public static Tile[,] tile;
		public static bool[] tileSolid = new bool[512];
		public static bool[] tileSolidTop = new bool[512];
		public static Vector2 screenPosition;
		public static float UIScale = 1f;
		public static GameViewMatrixStub GameViewMatrix = new GameViewMatrixStub();
		public static SpriteBatch spriteBatch = new SpriteBatch();
		public static KeyboardState keyState;

		public static void BuildWorld()
		{
			tile = new Tile[200, 200];
			for (int x = 0; x < tile.GetLength(0); x++)
				for (int y = 0; y < tile.GetLength(1); y++)
					tile[x, y] = new Tile();
			tileSolid = new bool[512];
			tileSolidTop = new bool[512];
		}
	}

	public static class WorldGen
	{
		public static bool InWorld(int x, int y)
			=> Main.tile != null && x >= 0 && y >= 0 && x < Main.tile.GetLength(0) && y < Main.tile.GetLength(1);
	}

	public static class Wiring
	{
		public static void HitSwitch(int i, int j) { }
	}

	public static class NetMessage
	{
		public static void SendData(int msgType, int remoteClient, int ignoreClient, object text, int number, float number2) { }
	}

	public static class Collision
	{
		public static int SwitchCalls;

		public static bool SwitchTiles(Entity entity, Vector2 position, int width, int height, Vector2 oldPosition, int objType)
		{
			SwitchCalls++;
			return false;
		}
	}

	public static class PressurePlateHelper
	{
		public static void ResetPlayer(int player) { }
	}

	public static class On_Collision
	{
		public delegate bool orig_SwitchTiles_Entity_Vector2_int_int_Vector2_int(Entity entity, Vector2 position, int width, int height, Vector2 oldPosition, int objType);
		public delegate bool hook_SwitchTiles_Entity_Vector2_int_int_Vector2_int(orig_SwitchTiles_Entity_Vector2_int_int_Vector2_int orig, Entity entity, Vector2 position, int width, int height, Vector2 oldPosition, int objType);
		public static event hook_SwitchTiles_Entity_Vector2_int_int_Vector2_int SwitchTiles_Entity_Vector2_int_int_Vector2_int;
	}
}

namespace Terraria.GameContent { }

namespace Terraria.ID
{
	public static class MessageID
	{
		public const int HitSwitch = 59;
	}

	public static class NetmodeID
	{
		public const int SinglePlayer = 0;
	}

	public static class TileID
	{
		public static class Sets
		{
			public static int[] PressurePlate = new int[512];
		}
	}
}

namespace Terraria.Localization
{
	public class LocalizedText
	{
		public string Value { get; set; }
		public LocalizedText(string value) { Value = value; }
	}
}

namespace Terraria.GameInput
{
	public enum InputMode { Keyboard, XBoxGamepad, XBoxGamepadUI }

	public class TriggersSet
	{
		public Dictionary<string, bool> KeyStatus = new Dictionary<string, bool>();
		public Dictionary<string, InputMode> LatestInputMode = new Dictionary<string, InputMode>();
	}

	public class TriggerHost
	{
		public TriggersSet Current = new TriggersSet();
	}

	public static class PlayerInput
	{
		public static Vector2 GamepadThumbstickLeft;
		public static Vector2 GamepadThumbstickRight;
		public static TriggerHost Triggers = new TriggerHost();
	}
}

namespace Terraria.UI
{
	public enum InterfaceScaleType { Game }

	public class GameInterfaceLayer
	{
		public string Name;
		public GameInterfaceLayer(string name, InterfaceScaleType scale) { Name = name; }
	}

	public class LegacyGameInterfaceLayer : GameInterfaceLayer
	{
		public LegacyGameInterfaceLayer(string name, Func<bool> draw, InterfaceScaleType scale) : base(name, scale) { }
	}
}

namespace Terraria.ModLoader
{
	public class Logger
	{
		public void Info(string message) { }
		public void Info(object message) { }
	}

	public class Mod
	{
		public Logger Logger { get; set; } = new Logger();

		public virtual LocalizedText GetLocalization(string key, Func<string> makeDefaultValue = null)
			=> new LocalizedText(makeDefaultValue == null ? key : makeDefaultValue());
	}

	public class ModKeybind
	{
		public bool Current;

		public List<string> GetAssignedKeys(InputMode mode) => new List<string>();
	}

	public static class KeybindLoader
	{
		public static ModKeybind RegisterKeybind(Mod mod, string name, Keys key) => new ModKeybind();
	}

	public abstract class ModSystem
	{
		public Mod Mod { get; set; } = new Mod();
		public virtual void Load() { }
		public virtual void Unload() { }
		public virtual void OnWorldLoad() { }
		public virtual void OnWorldUnload() { }
		public virtual void UpdateUI(GameTime gameTime) { }
		public virtual void PostUpdatePlayers() { }
		public virtual void ModifyInterfaceLayers(List<GameInterfaceLayer> layers) { }
	}

	public static class ModContent
	{
		static readonly Dictionary<Type, object> Instances = new Dictionary<Type, object>();

		public static T GetInstance<T>() where T : class
		{
			if (!Instances.TryGetValue(typeof(T), out object o))
				Instances[typeof(T)] = o = Activator.CreateInstance(typeof(T));
			return (T)o;
		}
	}
}

namespace MeleeTerraria
{
	// The class name matches the namespace, so an imported Mod does not resolve as the base type.
	public class MeleeTerraria : Terraria.ModLoader.Mod { }
}

namespace MeleeTerraria.Common.Engine
{
	public struct MtbFighterState
	{
		public int Exists, ActionState;
		public float PosX, PosY;
	}

	public struct MtbPad
	{
		public uint Buttons;
		public float StickX, StickY, CStickX, CStickY, TriggerL, TriggerR;
		public uint Reserved;
	}

	public class CollisionMesh
	{
		public int OriginPxX, OriginPxY;
	}

	public sealed class EngineSession
	{
		public CollisionMesh Mesh = new CollisionMesh();
		public int Spawns;
		public bool HasFighter = true;
		public bool LocalDetached, LocalHeld;
		public MtbFighterState State;
		public readonly MtbFighterState[] OtherStates = new MtbFighterState[4];
		public readonly MtbPad[] OtherPads = new MtbPad[4];
		public readonly bool[] Human = new bool[4];
		public readonly bool[] Planned = new bool[4];
		public readonly bool[] OtherLive = new bool[4];

		public bool IsHuman(int slot) => slot > 0 && slot < 4 && Human[slot];
		public bool IsPlanned(int slot) => slot > 0 && slot < 4 && Planned[slot];
		public bool HasOther(int slot) => slot > 0 && slot < 4 && OtherLive[slot];
	}

	public static class EngineDriver
	{
		public static EngineSession Session;
		public static bool GaveUp;
		public static bool P1Active = true;
		public static bool CompanionsOnly;
		public static Vector2 TargetFeet;

		public static bool Active(Player p) => p != null && P1Active;
	}

	public static class TileCollision
	{
		public static float UnitsToPxX(float ux, int originPxX) => ux + originPxX;
		public static float UnitsToPxY(float uy, int originPxY) => uy + originPxY;
	}

	public static class CpuDummyRules
	{
		public static int LocalPort(bool[] cpu, int[] charKinds, bool port0HoldsTheMatch = false) => 0;
	}

	public static class CpuDummies
	{
		public static int PortOfSlot(int slot) => slot > 0 && slot < 4 ? slot : -1;
	}

	public static class MeleeCore
	{
		public const int MaxSlots = 4;
	}

	public static class NativeNana
	{
		public const int SubPartner = 1;
		public static readonly int[] Code = { -9, -9, -9, -9 };
		public static readonly MtbFighterState[] Partner = new MtbFighterState[4];

		public static int ReadStateSub(int slot, int sub, out MtbFighterState s)
		{
			if ((uint)slot >= 4)
			{
				s = default;
				return -9;
			}
			s = Code[slot] < 0 ? default : Partner[slot];
			return Code[slot];
		}
	}
}

namespace MeleeTerraria.Common.Camera
{
	public static class HostMovementGate
	{
		public static bool Gated(Player p) => false;
	}
}

namespace MeleeTerraria.Common.Combat
{
	public static class DummyBody
	{
		public static bool Bodyless(in MtbFighterState st) => st.Exists == 0 || (st.ActionState >= 0 && st.ActionState <= 13);
	}

	public static class AutoAimSystem
	{
		public static void Prepare(EngineSession s) { }
	}
}

namespace MeleeTerraria.Common.Configs
{
	public class ControlsConfig
	{
		public bool FighterSwitches = true;
		public bool KeyboardMeleeFighter;
		public ButtonIconChoice ButtonIcons = ButtonIconChoice.Auto;
	}

	public class EngineConfig
	{
		public bool DirectControllerInput = true;
		public bool LogControllerInput;
		public ControllerPreset ControllerLayout = ControllerPreset.NintendoSwitch;
		public static bool Enabled = true;

		public ButtonMap GetButtonMap() => ButtonMap.Default;
	}
}

namespace MeleeTerraria.Common.Debug
{
	public class LabScript
	{
		public static bool Driving;
		public static float StickX, StickY, CStickX, CStickY;
		public static bool Attack, Special, Jump, Grab, Shield;
	}

	public class LabSystem
	{
		public static bool AcceptsRealInput = true;
	}
}

namespace MeleeTerraria.Common.Input
{
	public interface IPadDeviceView
	{
		long DeviceAt(int index);
	}

	public sealed class PadView : IPadDeviceView
	{
		public long DeviceAt(int index) => 0;
	}

	public static class MeleeGamepads
	{
		public static long ConfirmableDevice(int index) => 0;
		public const int MaxPads = 4;
		public static readonly GamepadSample[] Samples = new GamepadSample[MaxPads];
		public static int ConnectedMask = 1;
		public static GamepadRoute Route = GamepadRoute.XInput;
		public static bool LastPollFocused = true;
		public static Action<string> Log;
		public static Func<bool> Focused;
		public static readonly IPadDeviceView Devices = new PadView();

		public static PadIdentity IdentityOf(int index) => PadIdentity.Unknown();

		public static bool IsConnected(int index) => index >= 0 && index < MaxPads && (ConnectedMask & (1 << index)) != 0;

		/// <summary>dual reader: each controller has its own API (the real one: XInput's list, SDL for the extras); the stub's pads all go through <see cref="Route"/>.</summary>
		public static GamepadRoute RouteOf(int index) => IsConnected(index) ? Route : GamepadRoute.None;

		public static int FnaIndexOf(int index) => index;

		public static void Poll(uint tick) { }

		public static GamepadSample Get(int index) => (uint)index < MaxPads ? Samples[index] : default;

		public static string Describe(GamepadRoute route) => route.ToString();
	}

	public static class MeleeCursorSystem
	{
		public static bool Active;
	}

	public sealed class PadLinks
	{
		public enum Change { None, Unlinked, Linked, Several }

		public int ReadIndex(int port, IPadDeviceView view) => -1;

		public int IndexOf(int port, IPadDeviceView view) => -1;

		internal static GamepadButtons HeldOn(in GamepadSample pad, bool gameCube) => pad.Buttons;

		// LocalPads.LinkPanelTerrarian (S20-H1): not under test here (panelpick runs it).
		public void Confirm(long[] devices, int[] indices, bool[] plays, bool[] withController) { }

		public Change Step(IPadDeviceView view, GamepadButtons[] held, out int port)
		{
			port = -1;
			return Change.None;
		}
	}

	public static class TerrarianPads
	{
		public static int Slot0Pad(bool slot0Detached, int fighterRead, int p1Assigned) => slot0Detached ? p1Assigned : fighterRead;

		public static int PartnerPad(int assigned, int slot0Pad) => assigned >= 0 && assigned == slot0Pad ? -1 : assigned;
	}
}

namespace MeleeTerraria.Common.Multiplayer
{
	public enum PortKind { Closed, Human, Cpu }

	public struct PortBinding
	{
		public PortKind Kind;
	}

	public interface IMeleeMatchSetup
	{
		PortBinding[] Ports { get; }
		int PadOf(int port);
	}

	public static class MeleeMatchSetup
	{
		public static IMeleeMatchSetup Current;
		public static Func<IMeleeMatchSetup, int, int> Resolve = (setup, preferred) => preferred;

		public static int ResolveLocalPad(IMeleeMatchSetup setup, int preferred) => Resolve(setup, preferred);
	}
}

namespace MeleeTerraria.Common.Terrasmash
{
	public sealed class TerrasmashMatchPlan
	{
		public const int PortCount = 4;
		public readonly int[] PadOf = { -1, -1, -1, -1 };
		public readonly PortKind[] Kinds = new PortKind[PortCount];
		public readonly int[] CharKinds = { -1, -1, -1, -1 };
		public bool Port0IsTerrarian;

		public bool DirectInputNow(bool liveOption) => true;
	}

	public static class TerrasmashSystem
	{
		public static TerrasmashMatchPlan Plan { get; set; }
	}

	public static class StageSelectSystem
	{
		public static bool IsOpen;
	}

	public static class PauseMenuSystem
	{
		public static bool IsOpen;
	}

	public static class StageFighterPad
	{
		public static bool Blocked(bool stageSelectOpen) => stageSelectOpen;

		public static MeleePad ForEngine(bool stageSelectOpen, MeleePad live) => Blocked(stageSelectOpen) ? default : live;
	}
}

namespace MeleeTerraria.Common.Systems
{
	public static class CharacterSelectSystem
	{
		public static bool IsOpen;
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	public static class CssSystem
	{
		public static bool IsOpen;
	}

	public static class CssMatchStart
	{
		public static bool InputLocked;
	}
}

namespace MeleeTerraria.Common.UI.Results
{
	public static class ResultsSystem
	{
		public static bool Active;
	}
}

namespace MeleeTerraria.Common.UI.Prompts
{
	public static class InputPrompts
	{
		public static void DrawBorder(SpriteBatch spriteBatch, string text, Vector2 pos, Color color, float scale, float origin, float max, float zoom = 1f)
		{
		}
	}
}

namespace MeleeTerraria.Common.Debug.Autotest
{
	// The lab autotest drives slot 0 only in the lab; MeleeControls reads these two. Never driving here.
	public static class AutotestDirector
	{
		public static bool Driving => false;
		public static global::MeleeTerraria.Common.Input.MeleePad Pad => default;
	}
}
