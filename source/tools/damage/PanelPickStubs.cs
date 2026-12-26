// SPDX-License-Identifier: GPL-3.0-or-later
// panelpick: Terraria and the mod's Terraria-bound types as stand-ins, so the REAL MeleePlayer.Selection.cs and LocalPads.cs compile and run
// next to the real controller reader and match setup. Only what those files name is here.
using System;
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Input;

namespace Terraria
{
	public class Mount
	{
		public bool Active;
		public void Dismount(Player p) => Active = false;   // Mount.Dismount does nothing without a mount
	}

	public sealed class Sleeping
	{
		public bool isSleeping;
		public void StopSleeping(Player p, bool multiplayerBroadcast = true) => isSleeping = false;
	}

	public sealed class Sitting
	{
		public bool isSitting;
		public void SitUp(Player p, bool multiplayerBroadcast = true) => isSitting = false;
	}

	public class Player
	{
		public bool dead, pulley, shimmering, tongued;
		public readonly Mount mount = new();
		public readonly Sleeping sleeping = new();
		public readonly Sitting sitting = new();
		public readonly int[] grappling = { -1 };
		public readonly System.Collections.Generic.HashSet<int> Buffs = new();
		public bool HasBuff(int type) => Buffs.Contains(type);
		public void RemoveAllGrapplingHooks() => grappling[0] = -1;
		/// <summary>MeleePlayer.HostOwnsMovement, term by term (PanelPickTests checks the list against MeleePlayer.cs).</summary>
		public bool Held => dead || mount.Active || pulley || sleeping.isSleeping || grappling[0] >= 0 || sitting.isSitting
			|| shimmering || HasBuff(ID.BuffID.Shimmer) || tongued || HasBuff(ID.BuffID.TheTongue);
		public Vector2 position, velocity, Center;
		public int fallStart;
		public bool controlLeft, controlRight, controlUp, controlDown, controlJump, controlUseItem, controlUseTile, controlThrow, controlHook,
			controlMount, controlQuickHeal, controlQuickMana;
	}

	public static class Main
	{
		public static uint GameUpdateCount;
		public static readonly System.Collections.Generic.List<string> Chat = new();
		public static void NewText(string text, Color color) => Chat.Add(text);
	}
}

namespace Terraria.ID
{
	public static class BuffID { public const int Shimmer = 353, TheTongue = 38; }
}

namespace Terraria.ModLoader
{
	public class Logger { public void Info(object o) { } public void Warn(object o) { } }
	public static class ModContent { public static T GetInstance<T>() where T : class, new() => new T(); }
}

namespace MeleeTerraria
{
	public class MeleeTerraria { public Terraria.ModLoader.Logger Logger = new(); }
}

namespace MeleeTerraria.Common.Players
{
	/// <summary>The fields MeleePlayer.Selection.cs writes (the real ones live in MeleePlayer.cs).</summary>
	public partial class MeleePlayer
	{
		public sealed class Part
		{
			public void Clear() { }
			public void Release() { }
			public void Cancel() { }
			public void Reset() { }
			public void Exit() { }
		}

		public Terraria.Player Player = new();
		public bool MeleeModeActive = true, Tumbling, JustKOd;
		public string EngineFighter = "Mario", AnimClipName;
		public float Percent, TumbleRotation, SmashCharge;
		public int Stocks, HitstunFrames, HitlagFrames, LCancelWindow, AnimFrame;
		public Vector2 HitlagOffset;
		private int _techWindow, _jabStage, _jabWindow;
		private bool _chargingSmash, _atkHeld, _spcHeld, _wasGrounded;
		private float _lastHitDamage, _animTime;
		private string _lastClip;
		private readonly Part Launch = new(), Movement = new(), Attack = new(), Defense = new(), Grab = new(), Water = new(), Input = new();
	}
}

namespace MeleeTerraria.Common.Engine
{
	public struct EnginePad
	{
		public PadButton Buttons;
		public static EnginePad FromRaw(MeleePad raw) => new() { Buttons = raw.Buttons };
	}

	public sealed class EngineSession
	{
		public readonly bool[] Humans = new bool[4];
		public readonly EnginePad[] OtherPads = new EnginePad[4];
		public bool LocalDetached, LocalHeld;
		public bool IsHuman(int slot) => Humans[slot];
	}

	public static class CpuDummies
	{
		/// <summary>The Melee port of engine slot 0 (CpuDummyRules.LocalPort of the creation).</summary>
		public static int Local;
		public static int PortOfSlot(int slot) => slot == 0 ? Local : slot == Local ? 0 : slot;
	}

	public static partial class EngineDriver
	{
		public static EngineSession Session;
		/// <summary>There are partners (humans or CPUs) in the engine's match.</summary>
		public static bool Partners;
		public static bool Rejoined, RejoinedHeld;
		public static bool FightersPlayHere = true;
		public static string GiveUpReason;
		public static int Selected = -1;
		public static bool HasCompanions => Partners;
		public static bool CompanionsOnly => Partners && Session.LocalDetached;
		public static bool DetachLocal() { Session.LocalDetached = true; return true; }
		public static bool RejoinLocal(Terraria.Player p, int kind)
		{
			Rejoined = true;
			RejoinedHeld = p.Held;
			Session.LocalDetached = false;
			return true;
		}
		public static void ReleaseFighter() { }
		public static void SelectFighter(int kind) => Selected = kind;
	}
}

namespace MeleeTerraria.Common.Terrasmash
{
	public static class TerrasmashSystem
	{
		public static TerrasmashMatchPlan Plan;
		public static void ReleaseForTerrarian() => Plan = null;
		public static void ReleaseLocalForTerrarian() { }
	}

	public static class StageSelectSystem { public static bool IsOpen => false; }
}

namespace MeleeTerraria.Common.Modes
{
	public static class MatchEnvironmentSystem { public static bool Match; public static bool LocalMatchWanted(out int box) { box = 0; return Match; } }
	public static class MeleeModes
	{
		public static void ResetForWorld() { }
		public static void ReleaseLocal() { }
		public static void NoteNewLife() { }
	}
}

namespace MeleeTerraria.Common.UI.Css
{
	public static class CssSystem { public static void ReleaseForTerrarian() { } }

	/// <summary>FightMusic.cs reads this constant; same value as CssMenu.ModeMenuSession (as terrarian-css does).</summary>
	public sealed class ModeMenuSession { public const int MaxVisibleRows = 4; }
}

namespace MeleeTerraria.Common.Combat
{
	public static class BlastZone { public static void PlaceAt(Vector2 at) { } }
	public static class AutoAimSystem { public static void Prepare(global::MeleeTerraria.Common.Engine.EngineSession s) { } }
	public static class HitBridge
	{
		public sealed class Set { public void ResetSlot(int slot) { } }
		public static readonly Set Victims = new();
		public static void Reset() { }
	}
}

namespace MeleeTerraria.Common.Debug
{
	public static class LabScript { public static bool Driving => false; }
	public static class LabSystem { public static bool AcceptsRealInput => true; }
}

namespace MeleeTerraria.Common.Mechanisms
{
	public static class PressSources { public struct Result { public bool SuppressPad, SuppressKey; } }
	public static class MechanismSystem
	{
		public static GamepadButtons LeftButtonOf(int index) => GamepadButtons.X;
		public static int DeviceKey(int index, ButtonMap map) => 0;
		public static PressSources.Result Decide(int slot, bool pad, bool key, int deviceKey, int index) => default;
	}
}

namespace MeleeTerraria.Common.Systems
{
	public static class HotbarInputMask { public static void Restore() { } }
}

namespace MeleeTerraria.Common.Rendering
{
	public static class Unused { }
}

namespace MeleeTerraria.Common.Input
{
	public static class MechanismButtons { public static GamepadSample Without(GamepadSample s, GamepadButtons b) => s; }
	public static class MeleeCursorSystem { public static void Release() { } }
	public static class MeleeControls
	{
		public static int PreferredControllerIndex = 0;
		/// <summary>What the fighter read in the last tick it was one (the test sets it as MeleeControls.ReadController does).</summary>
		public static int LastControllerIndex = -1;
		public static bool ControllersDirect => true;
		public static ButtonMap CurrentButtonMap() => ButtonMap.Default;
		public static void ReleaseController() => LastControllerIndex = -1;
	}
}

namespace MeleeTerraria.Common.Fighters
{
	public static class MeleeAnimMap { public const string Idle = "Wait1"; }
}
