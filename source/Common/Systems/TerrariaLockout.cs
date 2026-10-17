// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.Graphics.Capture;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// D-user-terraria-lockout: while the local player is a Melee fighter, none of Terraria's own player tools work.
	///
	/// The fighter only meets the world through enemies, bosses and traps. Mounts and minecarts, grappling hooks, every
	/// teleport, beds, chairs, ropes, item use and the quick-use keys, the hotbar, dropping items, the inventory, the
	/// map, tile interactions (doors, chests, signs, levers...), mining and placing, and town NPCs all stop doing
	/// anything. The full list of routes, each with the hook that closes it, is docs/TERRARIA_LOCKOUT.md.
	///
	/// Three rules shape every block:
	///  1. The EFFECT is blocked, never the raw input. The Melee controls (MeleeControls: Terraria's Up/Down/Left/Right
	///     triggers, the mod's own keybinds, the controller read directly) reach the engine untouched. What gets cleared
	///     is Terraria's interpretation of the input (Player.controlUseItem, controlHook...) or the action itself (a hook
	///     returning false, a detour skipping the call).
	///  2. Ways IN are blocked, ways OUT are not. If the player was already on a mount, a rope, a hook or a bed when the
	///     lockout started (the engine switched on mid-ride, the lab's MELEE_LAB_HOST), dismounting, jumping off and
	///     getting up still work, and MeleePlayer.HostOwnsMovement keeps showing the Terraria player meanwhile.
	///  3. What the world forces stays as it is: the Wall of Flesh tongue, the shimmer (its unstuck teleport included),
	///     being grabbed, pressure plates and traps.
	///
	/// Gate: the local player, the native engine switched on (EngineConfig.UseMeleeEngine) and Melee mode active. With the
	/// engine switched off everything is Terraria's again.
	/// </summary>
	public static class TerrariaLockout
	{
		/// <summary>True while this player's Terraria tools are switched off. Only ever true for the local player.</summary>
		public static bool Blocks(Player p)
		{
			if (p == null || Main.dedServ || Main.gameMenu || !p.active || p.dead || p.whoAmI != Main.myPlayer)
				return false;
			if (!EngineConfig.Enabled)
				return false;
			return p.GetModPlayer<MeleePlayer>().MeleeModeActive;
		}

		/// <summary>The local player is locked out (for hooks that get no player).</summary>
		public static bool BlocksLocal => !Main.dedServ && !Main.gameMenu && Blocks(Main.LocalPlayer);

		/// <summary>
		/// True while the fighter, not Terraria, moves this player: Terraria's own jump is then switched off too. While
		/// Terraria owns the player (a mount, a rope, a hook, a bed that were already there) the jump is the way out.
		/// </summary>
		public static bool FighterOwnsMovement(Player p)
			=> Blocks(p) && !p.GetModPlayer<MeleePlayer>().HostOwnsMovement;

		/// <summary>
		/// Clears Terraria's own actions from this frame's processed controls: item use, interact, drop, hook, the
		/// auto-select (torch) and smart cursor keys, the quick heal / mana / mount keys, the Journey menu and every map
		/// key. Directions are left alone (the engine reads them), and so is the quick mount key while already mounted
		/// (it is how the player gets off).
		/// </summary>
		public static void ClearHostActions(Player p)
		{
			p.controlUseItem = false;
			p.controlUseTile = false;
			p.controlThrow = false;
			p.controlHook = false;
			p.controlTorch = false;
			p.controlSmart = false;
			p.controlQuickHeal = false;
			p.controlQuickMana = false;
			p.controlCreativeMenu = false;
			if (!p.mount.Active)
				p.controlMount = false;
			p.mapZoomIn = false;
			p.mapZoomOut = false;
			p.mapAlphaUp = false;
			p.mapAlphaDown = false;
			p.mapFullScreen = false;
			p.mapStyle = false;
		}

		/// <summary>
		/// A window Terraria's own Inventory key closes before it would open the inventory (Player.ToggleInv, in that
		/// order): the full map, building mode, the settings menu, a fancy UI, camera mode, an NPC chat, a sign, the
		/// dresser, the inventory itself. While one is open, Esc keeps its vanilla meaning (close it).
		/// </summary>
		public static bool HostWindowOpen(Player p)
			=> Main.mapFullscreen || PlayerInput.InBuildingMode || Main.ingameOptionsWindow || Main.inFancyUI
			   || (CaptureManager.Instance != null && CaptureManager.Instance.Active)
			   || p.talkNPC >= 0 || p.sign >= 0 || Main.clothesWindow || Main.playerInventory;

		/// <summary>
		/// Closes what Terraria may have opened anyway, or what was already open when the lockout started:
		///  - the inventory (IngameOptions.Close goes back to it, setting Main.playerInventory);
		///  - a bank or chest (Player.chest; the hidden "Interface Logic 3" layer is what would normally reset it once the
		///    inventory is closed);
		///  - an NPC chat (with its shop, its "Pet" button...) or a sign, through Terraria's own Main.CloseNPCChatOrSign.
		/// </summary>
		public static void CloseHostWindows(Player p)
		{
			if (Input.MeleeCursorSystem.Active)
				return;
			Main.playerInventory = false;
			Main.InGuideCraftMenu = false;
			Main.InReforgeMenu = false;
			if (p.chest != -1)
				p.chest = -1;
			if (p.talkNPC >= 0 || p.sign >= 0)
				Main.CloseNPCChatOrSign();
		}

		/// <summary>
		/// A projectile of the locked-out local player that comes from Terraria's own tools: friendly, not hostile, not a
		/// trap, not a town NPC's (in single player traps and town NPCs fire with Main.myPlayer as owner too), and not one
		/// of this mod's own. These never hurt an NPC or another player during the lockout (TerrariaLockoutPlayer.CanHit*).
		/// d2d-reflect (review R1): never an enemy projectile a human fighter reflected (HitBridgeProjectile.Reflected): the reflect
		/// makes it the local player's and friendly so that Terraria lets it hit NPCs (the decision is TerrariaLockoutRule's).
		/// </summary>
		public static bool IsLockedOutTool(Projectile proj)
		{
			bool ownerIsPlayer = proj.owner >= 0 && proj.owner < Main.maxPlayers;
			return TerrariaLockoutRule.IsLockedOutTool(proj.friendly, proj.hostile, proj.trap, proj.npcProj, IsOwnModContent(proj), ownerIsPlayer,
				ownerIsPlayer && Blocks(Main.player[proj.owner]), Combat.HitBridgeProjectile.IsReflected(proj));
		}

		/// <summary>A minion, a sentry or a pet of the locked-out local player (not one of this mod's own projectiles).</summary>
		public static bool IsLockedOutSummon(Projectile proj)
			=> (proj.minion || proj.sentry || Main.projPet[proj.type]) && !IsOwnModContent(proj)
			   && proj.owner >= 0 && proj.owner < Main.maxPlayers && Blocks(Main.player[proj.owner]);

		private static bool IsOwnModContent(Projectile proj)
			=> proj.ModProjectile != null && proj.ModProjectile.Mod == ModContent.GetInstance<MeleeTerraria>();

		private static bool[] _summonBuffs;

		/// <summary>
		/// A minion buff: the buff of any item (vanilla or modded) that shoots a minion or a sentry
		/// (ContentSamples.ItemsByType / ProjectilesByType, built once per loaded buff count), plus the Stardust Guardian's,
		/// which comes from the armor set, not from an item. Generic on purpose: there is no vanilla set of minion buffs
		/// (BuffID.Sets has none) and mods add their own.
		/// </summary>
		public static bool IsSummonBuff(int type)
		{
			if (type <= 0)
				return false;
			if (_summonBuffs == null || _summonBuffs.Length != BuffLoader.BuffCount)
			{
				var set = new bool[BuffLoader.BuffCount];
				foreach (Item item in ContentSamples.ItemsByType.Values)
				{
					if (item == null || item.buffType <= 0 || item.buffType >= set.Length || item.shoot <= ProjectileID.None)
						continue;
					if (ContentSamples.ProjectilesByType.TryGetValue(item.shoot, out Projectile shot) && shot != null
					    && (shot.minion || shot.sentry))
						set[item.buffType] = true;
				}
				if (BuffID.StardustGuardianMinion < set.Length)
					set[BuffID.StardustGuardianMinion] = true;
				_summonBuffs = set;
			}
			return type < _summonBuffs.Length && _summonBuffs[type];
		}

		/// <summary>
		/// Right-click interactions Terraria runs while DRAWING projectiles, outside any interface layer and outside the
		/// player's controls: Chester, the Flying Piggy Bank / Money Trough, the Void Lens (Main.TryInteractingWith*) and
		/// the Potion of Return gate (PotionOfReturnGateInteractionChecker.ShouldBlockInteraction). All of them require
		/// Player.BlockInteractionWithProjectiles == 0; Main.DoUpdate counts it down by one per frame (only while the
		/// right button is up), so it is topped up every frame of the lockout.
		/// </summary>
		public static void BlockProjectileInteractions()
		{
			if (Player.BlockInteractionWithProjectiles < 3)
				Player.BlockInteractionWithProjectiles = 3;
		}

		/// <summary>True when the keyboard is busy with text (chat, a sign, a chest name).</summary>
		public static bool Typing => Main.drawingPlayerChat || Main.editSign || Main.editChest || Main.blockInput;

		/// <summary>
		/// True when this frame's press of a Terraria trigger came from a controller (TriggersSet.LatestInputMode; the
		/// vanilla test is TriggersSet.IsInputFromGamepad, private: modes above Mouse are the gamepad ones).
		/// </summary>
		public static bool FromGamepad(string trigger)
			=> PlayerInput.Triggers.Current.LatestInputMode.TryGetValue(trigger, out InputMode m)
			   && (m == InputMode.XBoxGamepad || m == InputMode.XBoxGamepadUI);

		/// <summary>
		/// Teleports the player starts (TeleportationStyleID): an item (mirrors, potions, conches, the Shellphone, the
		/// rods), a pylon, a portal, the Queen Slime hook. A teleporter tile counts only when the wiring moves the player
		/// (Wiring.Teleport): mod code and the lab call Player.Teleport with the same default style 0 and must still work.
		/// Not here, so never blocked: DebugTeleport, ShimmerTownNPCTransform (the shimmer's unstuck teleport, which
		/// the world forces), MysticFrog, and any modded style.
		/// </summary>
		public static bool BlocksTeleport(Player p, int style, bool byTeleporterTile)
		{
			if (!Blocks(p))
				return false;
			if (style == TeleportationStyleID.TeleporterTile)
				return byTeleporterTile;
			return style == TeleportationStyleID.RodOfDiscord
			       || style == TeleportationStyleID.TeleportationPotion
			       || style == TeleportationStyleID.RecallPotion
			       || style == TeleportationStyleID.Portal
			       || style == TeleportationStyleID.MagicConch
			       || style == TeleportationStyleID.DemonConch
			       || style == TeleportationStyleID.PotionOfReturn
			       || style == TeleportationStyleID.TeleportationPylon
			       || style == TeleportationStyleID.QueenSlimeHook
			       || style == TeleportationStyleID.ShellphoneSpawn;
		}
	}

	/// <summary>
	/// Hides the hotbar inputs (number keys, mouse wheel, the controller's hotbar buttons and radials) from Terraria's
	/// hotbar code only, and puts them back right after.
	///
	/// The number keys are read inline in Player.Update (PlayerInput.Triggers.Current.Hotbar1..10) a few instructions
	/// after SetControls, with no hook of their own; the wheel and the controller bumpers go through Player.HandleHotbar
	/// (PlayerInput.ScrollWheelDelta, Triggers Current / JustReleased HotbarPlus and HotbarMinus); the controller radials
	/// through RadialHotbar / RadialQuickbar / DpadRadial1..4. Apply runs in SetControls, just before all of them;
	/// Restore runs in PreUpdateBuffs, the next hook after them (and again at PostUpdate and PostUpdatePlayers, in case
	/// a frame skips it). Outside that window every reader, the mod's keybinds and the UI's scrolling included, sees the
	/// real values: the mod's own keybinds are separate entries of KeyStatus and are never touched.
	/// </summary>
	public static class HotbarInputMask
	{
		private static readonly string[] Keys =
		{
			"Hotbar1", "Hotbar2", "Hotbar3", "Hotbar4", "Hotbar5", "Hotbar6", "Hotbar7", "Hotbar8", "Hotbar9", "Hotbar10",
			"HotbarPlus", "HotbarMinus", "RadialHotbar", "RadialQuickbar",
			"DpadRadial1", "DpadRadial2", "DpadRadial3", "DpadRadial4",
		};

		private const int Sets = 3;                       // Current, JustPressed, JustReleased
		private static readonly bool[,] _had = new bool[Sets, Keys.Length];
		private static readonly bool[,] _value = new bool[Sets, Keys.Length];
		private static int _scroll;
		private static bool _applied;
		private static uint _appliedTick;

		public static bool Applied => _applied;

		private static TriggersSet Set(int i) => i switch
		{
			0 => PlayerInput.Triggers.Current,
			1 => PlayerInput.Triggers.JustPressed,
			_ => PlayerInput.Triggers.JustReleased,
		};

		public static void Apply()
		{
			if (_applied)
			{
				if (_appliedTick == Main.GameUpdateCount)
					return;
				// Left over from a frame that never reached Restore (it threw): those values are stale, and
				// PlayerInput.UpdateInput has rebuilt the triggers since. Drop them instead of writing them back.
				_applied = false;
			}
			for (int s = 0; s < Sets; s++)
			{
				var status = Set(s).KeyStatus;
				for (int k = 0; k < Keys.Length; k++)
				{
					_had[s, k] = status.TryGetValue(Keys[k], out bool v);
					_value[s, k] = v;
					if (_had[s, k])
						status[Keys[k]] = false;
				}
			}
			_scroll = PlayerInput.ScrollWheelDelta;
			PlayerInput.ScrollWheelDelta = 0;
			_applied = true;
			_appliedTick = Main.GameUpdateCount;
		}

		public static void Restore()
		{
			if (!_applied)
				return;
			_applied = false;
			for (int s = 0; s < Sets; s++)
			{
				var status = Set(s).KeyStatus;
				for (int k = 0; k < Keys.Length; k++)
					if (_had[s, k])
						status[Keys[k]] = _value[s, k];
			}
			PlayerInput.ScrollWheelDelta = _scroll;
		}
	}

	/// <summary>The per-frame part of the lockout: controls, held item, hotbar, ropes, dashes, teleport checks.</summary>
	public class TerrariaLockoutPlayer : ModPlayer
	{
		/// <summary>The hotbar slot held when the lockout started; kept until it ends (-1: none).</summary>
		private int _pinnedSlot = -1;

		/// <summary>The lockout held on this player's previous update (summons go on the frame it starts).</summary>
		private bool _wasBlocking;

		/// <summary>
		/// Start of the frame: an inventory Terraria reopened since the last update (IngameOptions.Close() does, when the
		/// settings menu closes from a click during drawing) is closed before anything of this frame looks at it.
		/// </summary>
		public override void PreUpdate()
		{
			if (Player.whoAmI == Main.myPlayer && !Main.ingameOptionsWindow && TerrariaLockout.Blocks(Player))
				TerrariaLockout.CloseHostWindows(Player);
		}

		/// <summary>
		/// Runs inside TriggersSet.CopyInto, right after Terraria turned this frame's triggers into Player.control*
		/// and BEFORE Player.Update reads the quick heal / mana / mount, smart cursor, Journey menu and map keys (they
		/// are all handled before SetControls). Only Terraria's interpretation is cleared.
		/// </summary>
		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (TerrariaLockout.Blocks(Player))
				TerrariaLockout.ClearHostActions(Player);
		}

		/// <summary>
		/// The last word on this frame's controls (ModPlayer.SetControls runs just before ToggleInv, the hotbar keys,
		/// the torch swap, the drop check, the hook and the item check). Clears the actions again, Terraria's own jump
		/// while the fighter moves the player, masks the hotbar inputs, and remembers the held slot.
		/// </summary>
		public override void SetControls()
		{
			if (!TerrariaLockout.Blocks(Player))
			{
				_pinnedSlot = -1;
				return;
			}

			TerrariaLockout.ClearHostActions(Player);

			// Terraria's jump, double jumps, wings, rocket boots and carpet all start from controlJump; the fighter's jump
			// comes from the Melee controls, never from this field.
			//
			// The directions (controlUp/Down/Left/Right) are NOT cleared, not even Up. Attempt 2 cleared controlUp and
			// that broke Terraria's own release latch: UpdateControlHolds then wrote releaseUp = true every frame, so a
			// held Up read as a new press each frame and double-tapped the armor set bonus with "Reversed Up/Down armor
			// set bonuses" on (verifier R2). What "up" did is closed where it acts instead: gravity (gravControl in
			// PostUpdateMiscEffects), the Step Stool (UpdatePortableStoolUsage detour), set bonuses (KeyDoubleTap /
			// KeyHoldDown detours and UpdateArmorSets skipped).
			if (TerrariaLockout.FighterOwnsMovement(Player))
				Player.controlJump = false;

			if (_pinnedSlot < 0)
				_pinnedSlot = Player.selectedItem;

			// Not while a window owns the wheel (camera mode, the settings menu, a fancy UI...).
			if (!TerrariaLockout.HostWindowOpen(Player) && !TerrariaLockout.Typing)
				HotbarInputMask.Apply();
		}

		/// <summary>
		/// First hook after the hotbar code: put the inputs back and undo any slot change that got through. Also the
		/// summons: on the frame the lockout starts (entering the world, switching the engine on, respawning) every
		/// minion, sentry and pet goes. On every frame of the lockout the buffs that would act for Terraria go before
		/// UpdateBuffs runs them (RemoveToolBuffs). The equipment pet slots cannot put a pet buff back: UpdatePet and
		/// UpdatePetLight do not run during the lockout (detours in TerrariaLockoutSystem; attempt 2 let them run and they
		/// re-added the buff with its summon sound every frame, verifier R1). Anything that still spawns a summon (a set
		/// bonus of another mod, say) is removed by LockoutGlobalProjectile.PreAI before it acts.
		/// </summary>
		public override void PreUpdateBuffs()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			HotbarInputMask.Restore();
			KeepSlot();

			bool blocks = TerrariaLockout.Blocks(Player);
			if (blocks)
			{
				if (!_wasBlocking)
					DismissSummons();
				RemoveToolBuffs();

				// Journey's god mode, already on: Player.Update copies it from the power every frame (IL_2136-IL_214a, after
				// ResetEffects and before this hook), and Player.Hurt returns 0 on it before ImmuneTo: no hit would reach the
				// fighter. Switched off here and again in PostUpdate, so it is off for every Hurt until the next IL_214a. The
				// power itself is not touched: leaving Smash mode, IL_214a turns it back on the next frame.
				Player.creativeGodMode = false;
			}
			_wasBlocking = blocks;
		}

		/// <summary>Dead: the next frame alive in Smash mode counts as a new start (the user's "and on respawn").</summary>
		public override void UpdateDead() => _wasBlocking = false;

		public override void OnEnterWorld() => _wasBlocking = false;

		/// <summary>
		/// The vanilla way, as the game does it itself: Projectile.Kill() (OnKill hooks, network sync) for every minion,
		/// sentry and pet projectile this player owns, then Player.DelBuff for their buffs (RemoveToolBuffs), before
		/// UpdateBuffs could summon them again.
		/// </summary>
		private void DismissSummons()
		{
			for (int i = 0; i < Main.maxProjectiles; i++)
			{
				Projectile proj = Main.projectile[i];
				if (proj.active && proj.owner == Player.whoAmI && TerrariaLockout.IsLockedOutSummon(proj))
					proj.Kill();
			}
			RemoveToolBuffs();
		}

		/// <summary>
		/// Buffs that would act for Terraria during the lockout, removed with Player.DelBuff on every frame of it, in
		/// PreUpdateBuffs, so UpdateBuffs never runs them:
		///  - vanity and light pets (Main.vanityPet / Main.lightPet): their Update spawns the pet again
		///    (BuffHandle_SpawnPetIfNeeded);
		///  - every minion buff (TerrariaLockout.IsSummonBuff: the buff of any item, vanilla or modded, whose shot is a
		///    minion or a sentry, plus the Stardust Guardian's). Most delete themselves once their minion is gone, but not
		///    all: the Finch Staff's (BuffID.BabyBird) summons the finch again every frame while the staff is in the
		///    inventory (UpdateBuffs IL_17BF FindItem(ItemID.BabyBirdStaff) -> IL_1813 NewProjectile), and Abigail's
		///    (BuffID.AbigailMinion) runs UpdateAbigailStatus (IL_190B);
		///  - the Chlorophyte leaf crystal (BuffID.LeafCrystal): UpdateBuffs refreshes it to 18000 and keeps
		///    Player.crystalLeaf on by itself (IL_3DE9-IL_3DF7), set bonus or not, and the crystal shoots enemies;
		///  - the Inferno potion (BuffID.Inferno): UpdateBuffs itself sets every nearby enemy on fire with it
		///    (NPC.AddBuff, no player hook on the way), the one potion that attacks by itself (coordinator: "everything of
		///    Terraria stops serving the fighter").
		/// The other buffs stay: they only change the Terraria player's stats or senses, which the fighter does not use.
		/// </summary>
		private void RemoveToolBuffs()
		{
			for (int b = 0; b < Player.buffType.Length; b++)
			{
				int type = Player.buffType[b];
				bool tool = type == BuffID.Inferno || type == BuffID.LeafCrystal || TerrariaLockout.IsSummonBuff(type)
				            || (type > 0 && type < Main.vanityPet.Length && (Main.vanityPet[type] || Main.lightPet[type]));
				if (tool)
				{
					Player.DelBuff(b);   // compacts the list: the next buff is now at b
					b--;
				}
			}
		}

		/// <summary>
		/// After every accessory, buff and set bonus has set its flags (UpdateBuffs, UpdateEquips, UpdateArmorSets) and
		/// before the rope check (FindPulley), DashMovement and the gravity flip:
		///  - no rope or vine climbing;
		///  - no accessory dash (Tabi, Master Ninja Gear, the Shield of Cthulhu, which also hits enemies, Solar armor);
		///  - no gravity flip (Gravitation Potion: gravControl; Gravity Globe: gravControl2). With both off, Player.Update
		///    sets gravDir back to 1 the same frame (its final else after the two checks), so a gravity already flipped
		///    when Smash mode starts is undone too. A forced flip (forcedGravity) is the world's and stays.
		/// </summary>
		public override void PostUpdateMiscEffects()
		{
			if (!TerrariaLockout.Blocks(Player))
				return;

			// Player.Update calls FindPulley only when ropeCount, after its own decrement, is 0. 2 -> 1 every frame.
			if (!Player.pulley)
				Player.ropeCount = Math.Max(Player.ropeCount, 2);

			Player.dashType = 0;
			Player.gravControl = false;
			Player.gravControl2 = false;

			// UpdateArmorSets does not run during the lockout (detour), and it is the method that switches the Vortex
			// stealth off when the armor is not worn (its else branch): the toggle would otherwise stay as it was, and the
			// stealth lowers the enemies' aggro.
			Player.vortexStealthActive = false;
		}

		// The damage family is closed by TerrariaLockoutSystem's detour of Player.ApplyDamageToNPC (integration, wave 1,
		// docs/VERIFY_lockout.md attempt 3, C1/C2), NOT by a CanHitNPC override: PlayerLoader.CanHitNPCWithProj asks
		// PlayerLoader.CanHitNPC first, so CanHitNPC => false also stopped this mod's own projectiles (decision (a)) and the
		// landmine explosion (projectile 164, owned by the player, no trap flag) before CanHitNPCWithProj below could let
		// them through.

		/// <summary>
		/// Every projectile hit on an NPC goes through Projectile.Damage -> CombinedHooks.CanHitNPCWithProj -> this, on the
		/// owner's ModPlayer: leftover minions, spores, bees, stars, leaf crystals, storms, boomerangs in flight, any
		/// accessory or modded projectile. Traps, town NPCs and this mod's own projectiles are left alone.
		/// </summary>
		public override bool? CanHitNPCWithProj(Projectile proj, NPC target)
			=> TerrariaLockout.IsLockedOutTool(proj) ? false : null;

		public override bool CanHitPvp(Item item, Player target) => !TerrariaLockout.Blocks(Player);

		public override bool CanHitPvpWithProj(Projectile proj, Player target) => !TerrariaLockout.IsLockedOutTool(proj);

		/// <summary>
		/// The held item's whole update (ItemCheck_Inner) is skipped: no use, no swing, no mining or placing, no
		/// Shift auto-select (SmartSelectLookup lives in there), no mount drill. The documented use of this hook.
		/// </summary>
		public override bool PreItemCheck() => !TerrariaLockout.Blocks(Player);

		/// <summary>Teleportation Potion spots and the Rod of Discord/Harmony (contexts "CheckForGoodTeleportationSpot", "TeleportRod").</summary>
		public override bool CanBeTeleportedTo(Vector2 teleportPosition, string context) => !TerrariaLockout.Blocks(Player);

		public override void PostUpdate()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			HotbarInputMask.Restore();
			if (!TerrariaLockout.Blocks(Player))
			{
				_pinnedSlot = -1;
				return;
			}
			KeepSlot();
			TerrariaLockout.BlockProjectileInteractions();
			if (!Main.ingameOptionsWindow)
				TerrariaLockout.CloseHostWindows(Player);

			// A channelled item still held when the lockout started (a yoyo, a flail, the Last Prism, a drill) is let go:
			// channel is the "button still held" signal those projectiles follow, and ItemCheck, which would clear it, no
			// longer runs.
			Player.channel = false;

			// Journey's god mode: see PreUpdateBuffs. Off until the next frame's IL_214a, which covers the fall check, the
			// NPC collisions and the projectile hits in between.
			Player.creativeGodMode = false;

			// No fall damage: Melee has none (coordinator's decision), and a Terraria fall is no enemy, boss or trap. The
			// next frame's check (Player.Update IL_1948-IL_1BC1, run on every frame the vertical speed is 0, which with the
			// engine writing the position is every frame) measures (position.Y / 16) - fallStart; both of its Hurt calls,
			// the normal one (skipped by noFallDmg or wings) and the petrified one (IL_1B1B, which ignores noFallDmg), read
			// that distance. Starting the fall here makes it zero; noFallDmg covers the rest of the normal branch.
			Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
			Player.noFallDmg = true;
		}

		private void KeepSlot()
		{
			if (_pinnedSlot >= 0 && Player.selectedItem != _pinnedSlot && TerrariaLockout.Blocks(Player))
				Player.selectedItem = _pinnedSlot;
		}
	}

	/// <summary>
	/// The routes no ModPlayer/Global hook reaches, as tModLoader detours (Terraria.On_*, the same mechanism
	/// MatchAudioSystem uses):
	///  - teleports by style, and the teleporter tile's wiring;
	///  - loadout switching (F1-F3, called straight from TriggersSet.CopyInto);
	///  - the doors that open by themselves when walked into;
	///  - Player.QuickMount when not mounted: its minecart branch (QuickMinecart -> LaunchMinecartHook) never asks
	///    CanUseItem, so this is a second barrier next to clearing controlMount (getting off still works);
	///  - Player.ToggleCreativeMenu (Journey's C): Main.DoUpdate_WhilePaused calls it straight from the trigger while the
	///    settings menu has the game paused, where no player hook runs;
	///  - Player.UpdatePortableStoolUsage (Step Stool), run with Player.controlUp hidden (directions are never cleared);
	///  - Main.TryFreeingElderSlime (the caged Elder Slime, freed with a right click before NPCLoader.CanChat is asked);
	///  - attempt 3, whole families at once:
	///     - the equipment: Player.ApplyEquipFunctional (every accessory, vanilla and modded through
	///       ItemLoader.UpdateAccessory, also from ModAccessorySlot), Player.GrantArmorBenefits (every armor piece,
	///       ItemLoader.UpdateEquip) and Player.UpdateArmorSets (every set bonus, ItemLoader.UpdateArmorSet, and the
	///       Stardust Guardian it spawns itself, verifier E11) do not run for the locked-out player. Terraria's flags are
	///       reset every frame by ResetEffects, so the gear simply does nothing for the fighter, and all of it is back the
	///       first frame after the lockout ends;
	///     - the set bonus keys: Player.KeyDoubleTap / KeyHoldDown (double tap / hold of down, or up with "Reversed
	///       Up/Down armor set bonuses") call PlayerLoader.ArmorSetBonusActivated / ArmorSetBonusHeld of every mod plus
	///       the Vortex stealth and the Forbidden storm, before SetControls (verifier E8). They only fire set bonuses:
	///       Melee's fast fall and platform drop come from Terraria's Down TRIGGER through MeleeControls, not from here;
	///     - the pet slots: Player.UpdatePet / UpdatePetLight put the pet buff back with the item's sound whenever it is
	///       missing (verifier R1).
	/// </summary>
	public class TerrariaLockoutSystem : ModSystem
	{
		/// <summary>True while Wiring.Teleport (a wired Teleporter tile) is running.</summary>
		private static bool _inWiringTeleport;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			On_Player.Teleport += Teleport;
			On_Wiring.Teleport += WiringTeleport;
			On_Player.TrySwitchingLoadout += TrySwitchingLoadout;
			On_DoorOpeningHelper.LookForDoorsToOpen += LookForDoorsToOpen;
			On_Player.QuickMount += QuickMount;
			On_Player.ToggleCreativeMenu += ToggleCreativeMenu;
			On_Player.UpdatePortableStoolUsage += UpdatePortableStoolUsage;
			On_Main.TryFreeingElderSlime += TryFreeingElderSlime;
			On_Player.ApplyEquipFunctional += ApplyEquipFunctional;
			On_Player.GrantArmorBenefits += GrantArmorBenefits;
			On_Player.UpdateArmorSets += UpdateArmorSets;
			On_Player.KeyDoubleTap += KeyDoubleTap;
			On_Player.KeyHoldDown += KeyHoldDown;
			On_Player.UpdatePet += UpdatePet;
			On_Player.UpdatePetLight += UpdatePetLight;
			On_Player.ApplyDamageToNPC += ApplyDamageToNPC;
		}

		public override void Unload()
		{
			if (Main.dedServ)
				return;
			On_Player.Teleport -= Teleport;
			On_Wiring.Teleport -= WiringTeleport;
			On_Player.TrySwitchingLoadout -= TrySwitchingLoadout;
			On_DoorOpeningHelper.LookForDoorsToOpen -= LookForDoorsToOpen;
			On_Player.QuickMount -= QuickMount;
			On_Player.ToggleCreativeMenu -= ToggleCreativeMenu;
			On_Player.UpdatePortableStoolUsage -= UpdatePortableStoolUsage;
			On_Main.TryFreeingElderSlime -= TryFreeingElderSlime;
			On_Player.ApplyEquipFunctional -= ApplyEquipFunctional;
			On_Player.GrantArmorBenefits -= GrantArmorBenefits;
			On_Player.UpdateArmorSets -= UpdateArmorSets;
			On_Player.KeyDoubleTap -= KeyDoubleTap;
			On_Player.KeyHoldDown -= KeyHoldDown;
			On_Player.UpdatePet -= UpdatePet;
			On_Player.UpdatePetLight -= UpdatePetLight;
			On_Player.ApplyDamageToNPC -= ApplyDamageToNPC;
			_inWiringTeleport = false;
		}

		/// <summary>Last guard: the hotbar mask never outlives the players' update.</summary>
		public override void PostUpdatePlayers() => HotbarInputMask.Restore();

		/// <summary>
		/// The damage family, closed in one place: every hit the Terraria player itself gives an NPC goes through
		/// Player.ApplyDamageToNPC. That covers the dash collisions (Shield of Cthulhu, Solar), thorns (Update_NPCCollision),
		/// the Inferno tick (UpdateBuffs) and the rest of its callers (CollideWithNPCs, JumpMovement, DashMovement, Update).
		/// The fighter's own hits do not come this way: the hit bridge and the C# engine call NPC.StrikeNPC / SimpleStrikeNPC
		/// directly. Projectiles never come this way either: they go through CanHitNPCWithProj (IsLockedOutTool), which
		/// lets traps, town NPCs' projectiles, landmines and this mod's own projectiles through.
		/// </summary>
		private static void ApplyDamageToNPC(On_Player.orig_ApplyDamageToNPC orig, Player self, NPC npc, int damage, float knockback,
			int direction, bool crit, DamageClass damageType, bool damageVariation)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, npc, damage, knockback, direction, crit, damageType, damageVariation);
		}

		private static void Teleport(On_Player.orig_Teleport orig, Player self, Vector2 newPos, int style, int extraInfo)
		{
			if (TerrariaLockout.BlocksTeleport(self, style, _inWiringTeleport))
				return;
			orig(self, newPos, style, extraInfo);
		}

		private static void WiringTeleport(On_Wiring.orig_Teleport orig)
		{
			bool outer = _inWiringTeleport;
			_inWiringTeleport = true;
			try
			{
				orig();
			}
			finally
			{
				_inWiringTeleport = outer;
			}
		}

		private static void TrySwitchingLoadout(On_Player.orig_TrySwitchingLoadout orig, Player self, int loadoutIndex)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, loadoutIndex);
		}

		/// <summary>
		/// DoorOpeningHelper opens a closed door the player pushes against (on by default with a controller,
		/// DoorAutoOpeningPreference). Closing the doors it already opened (LookForDoorsToClose) is left alone.
		/// </summary>
		private static void LookForDoorsToOpen(On_DoorOpeningHelper.orig_LookForDoorsToOpen orig, DoorOpeningHelper self, Player player)
		{
			if (TerrariaLockout.Blocks(player))
				return;
			orig(self, player);
		}

		/// <summary>Mounted: QuickMount dismounts first, which is the way out and stays. Not mounted: nothing, minecart included.</summary>
		private static void QuickMount(On_Player.orig_QuickMount orig, Player self)
		{
			if (TerrariaLockout.Blocks(self) && !self.mount.Active)
				return;
			orig(self);
		}

		private static void ToggleCreativeMenu(On_Player.orig_ToggleCreativeMenu orig, Player self)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self);
		}

		/// <summary>
		/// The stool is raised only while controlUp is held (and lowered as soon as it is not), so running the vanilla
		/// method with controlUp hidden keeps it down, or puts it down if it was up, without touching what anything else
		/// reads.
		/// </summary>
		private static void UpdatePortableStoolUsage(On_Player.orig_UpdatePortableStoolUsage orig, Player self)
		{
			if (!TerrariaLockout.Blocks(self))
			{
				orig(self);
				return;
			}
			bool up = self.controlUp;
			self.controlUp = false;
			try
			{
				orig(self);
			}
			finally
			{
				self.controlUp = up;
			}
		}

		private static bool TryFreeingElderSlime(On_Main.orig_TryFreeingElderSlime orig, int npcIndex)
			=> !TerrariaLockout.BlocksLocal && orig(npcIndex);

		private static void ApplyEquipFunctional(On_Player.orig_ApplyEquipFunctional orig, Player self, Item currentItem, bool hideVisual)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, currentItem, hideVisual);
		}

		private static void GrantArmorBenefits(On_Player.orig_GrantArmorBenefits orig, Player self, Item armorPiece)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, armorPiece);
		}

		private static void UpdateArmorSets(On_Player.orig_UpdateArmorSets orig, Player self, int i)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, i);
		}

		private static void KeyDoubleTap(On_Player.orig_KeyDoubleTap orig, Player self, int keyDir)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, keyDir);
		}

		private static void KeyHoldDown(On_Player.orig_KeyHoldDown orig, Player self, int keyDir, int holdTime)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, keyDir, holdTime);
		}

		private static void UpdatePet(On_Player.orig_UpdatePet orig, Player self, int i)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, i);
		}

		private static void UpdatePetLight(On_Player.orig_UpdatePetLight orig, Player self, int i)
		{
			if (TerrariaLockout.Blocks(self))
				return;
			orig(self, i);
		}
	}
}
