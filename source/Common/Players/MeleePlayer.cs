// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Players
{
	public partial class MeleePlayer : ModPlayer
	{
		/// <summary>Damage percent, Melee style. Only resets on stock loss.</summary>
		public float Percent;

		public int Stocks = 4;

		/// <summary>Frames of hitstun left. The player cannot act while this is above zero.</summary>
		public int HitstunFrames;

		/// <summary>Freeze frames on contact. Everything stops, including gravity.</summary>
		public int HitlagFrames;

		public bool Tumbling;

		// --- Melee launch state ---
		// A launch is TWO velocities added together: the knockback vector, whose speed
		// decays linearly, and the fighter's own velocity, which keeps getting gravity,
		// terminal velocity and air drift the whole time. See LaunchState -- switching
		// gravity off for the duration, which this did first, makes a launched fighter
		// float in a straight line instead of arcing.

		public readonly LaunchState Launch = new();

		public bool IsLaunched => Launch.Active;

		/// <summary>How far the fighter is rotated while tumbling, in screen radians.</summary>
		public float TumbleRotation;

		/// <summary>Pixel offset applied while frozen in hitlag, so the hit reads.</summary>
		public Vector2 HitlagOffset;

		private float _lastHitDamage;

		/// <summary>
		/// A last-resort percent cap, off by default.
		///
		/// Melee has no such thing: percent decides how FAR a hit throws you and the blast
		/// zone decides when you die. A flat threshold gets it backwards -- enormous
		/// launches become harmless and then a KO arrives out of nowhere at a number. It
		/// is kept only so a stuck fighter cannot live forever; BlastZone is the real rule.
		/// </summary>
		public static float KOPercent = 200f;

		/// <summary>
		/// While debugging, a KO costs no stock. Without it the fourth KO hands the
		/// player back to Terraria mid-test and the vanilla character reappears, which
		/// ends the session. Set false for a real match.
		/// </summary>
		public static bool InfiniteStocks = true;

		/// <summary>Set for one frame when a KO happens, so other systems can react.</summary>
		public bool JustKOd;

		/// <summary>Frames left in the L-cancel input window.</summary>
		public int LCancelWindow;

		/// <summary>Melee movement. Replaces Terraria's entirely while Melee mode is on.</summary>
		public readonly MeleeMovement Movement = new();

		/// <summary>The attack currently running, if any.</summary>
		public readonly AttackState Attack = new();

		/// <summary>Swimming. Melee has none, so this comes from Ultimate -- see WaterState.</summary>
		public readonly WaterState Water = new();

		/// <summary>Shield, rolls, dodges, teching, grabs and throws.</summary>
		public readonly DefenseState Defense = new();

		/// <summary>
		/// The grab: holding a Terraria enemy, pummelling it and throwing it.
		/// Separate from DefenseState because a grab outlives the Catch animation -- the
		/// enemy stays held for up to three seconds while the fighter is free to act.
		/// </summary>
		public readonly GrabState Grab = new();

		/// <summary>
		/// Melee's processed controller state: deadzones, the Z and shoulder synthesis,
		/// and the per-axis timers every smash and dash condition is built on.
		/// Stepped exactly once a frame, before anything reads it.
		/// </summary>
		public readonly MeleeInputState Input = new();

		/// <summary>Frames left in the window where hitting the ground can be teched.</summary>
		private int _techWindow;

		/// <summary>Held charge on a smash attack, 0..1.</summary>
		public float SmashCharge;
		private bool _chargingSmash;

		private bool _wasGrounded = true;
		private bool _atkHeld, _spcHeld;

		// Jab chain. Melee lets jab 1 flow into jab 2 and jab 3 inside a window the
		// fighter's own attributes give (Mario: 24 frames each).
		private int _jabStage;
		private int _jabWindow;

		/// <summary>Melee action name of the sheet being drawn.</summary>
		public string AnimClipName = MeleeAnimMap.Idle;

		/// <summary>Cell index into that sheet.</summary>
		public int AnimFrame;

		/// <summary>Real frames elapsed inside the current clip.</summary>
		private float _animTime;
		private string _lastClip = MeleeAnimMap.Idle;

		public string SelectedFighterName = "Mario";
		public Fighter Fighter => FighterRegistry.GetOrDefault(SelectedFighterName);

		/// <summary>
		/// The fighter the native engine creates (MeleeRoster name: "MARIO", "LINK"...), picked in the character select
		/// panel (default key Y) and saved with the player. The C# engine above (SelectedFighterName) only knows Mario.
		/// </summary>
		public string EngineFighter = MeleeRoster.DefaultName;
		public bool MeleeModeActive;

		/// <summary>
		/// True while Terraria, not this mod, should move the player.
		///
		/// The lesson from ER Mario: a transplanted movement system that owns the player
		/// unconditionally breaks everything the host still has to do. Mounts, grapples,
		/// pulleys, beds and death all belong to Terraria, so control goes back for them.
		/// The ownership table is in docs/CONTRACT.md.
		/// Also a chair (the lockout keeps the fighter out of chairs; one the world forces still goes to Terraria), the Wall of
		/// Flesh's tongue (The Tongue drags the player into the boss: a boss mechanic, D-coord-h7-debuffs; U01: with the native
		/// WOF bridge the buff is blocked and the engine pulls the fighter instead, HitBridgePlayer.PostUpdateBuffs) and shimmer (the
		/// player falls through the tiles): Terraria moves the player there, the Terraria player is shown, and the fighter is
		/// created again at the feet afterwards (docs/RENDER_BUGS.md, "Implementacion").
		/// </summary>
		public bool HostOwnsMovement => HostOwnsMovementExceptTongue || Player.tongued || Player.HasBuff(BuffID.TheTongue);

		public bool HostOwnsMovementExceptTongue =>
			Player.dead
			|| Player.mount.Active
			|| Player.pulley
			|| Player.sleeping.isSleeping
			|| Player.grappling[0] >= 0
			|| Player.sitting.isSitting
			|| Player.shimmering || Player.HasBuff(BuffID.Shimmer);

		public override void ResetEffects()
		{
			JustKOd = false;
			Tumbling = HitstunFrames > 0 && Tumbling;
		}

		public override void Initialize()
		{
			Percent = 0f;
			Stocks = 4;
			HitstunFrames = 0;
			HitlagFrames = 0;
			Launch.Clear();
		}

		public override void SaveData(TagCompound tag)
		{
			tag["fighter"] = SelectedFighterName;
			tag["meleeMode"] = MeleeModeActive;
			tag["engineFighter"] = EngineFighter;
			tag["terrarianSelected"] = _visit.Saved(TerrarianSelected); // tv-save
		}

		public override void LoadData(TagCompound tag)
		{
			TerrarianSelected = tag.ContainsKey("terrarianSelected") && tag.GetBool("terrarianSelected");
			if (tag.ContainsKey("fighter"))
				SelectedFighterName = tag.GetString("fighter");
			if (tag.ContainsKey("meleeMode"))
				MeleeModeActive = tag.GetBool("meleeMode");
			if (tag.ContainsKey("engineFighter"))
				EngineFighter = MeleeRoster.ByName(tag.GetString("engineFighter")).Name;
		}

		public override void OnEnterWorld()
		{
			// Only the local player gets a screen, and never on a dedicated server.
			if (Player.whoAmI != Main.myPlayer)
				return;

			Percent = 0f;
			Stocks = 4;
			HitstunFrames = 0;
			HitlagFrames = 0;
			Launch.Clear();

			Movement.Reset();
			Defense.Reset();
			Input.Reset();
			BlastZone.PlaceAt(Player.Center);

			// Straight into the match. The select screen is a placeholder for the real
			// Melee one, which is worth building only once the whole roster is in, so it
			// stays available on the K keybind and nothing opens it automatically.
			SelectedFighterName = "Mario";
			ResetFighterState();
			TerrarianSelected = _visit.Enter(TerrarianSelected, Main.netMode == NetmodeID.SinglePlayer); // tv-enter
			MeleeModeActive = !TerrarianSelected;
			_tellMultiplayer = _visit.Active; // tv-tell-later: a client enters with the menu still up, and Terraria empties the chat as it closes
			// The native engine creates the saved pick (Mario if none); the lab's MELEE_FIGHTER still wins over it.
			if (MeleeModeActive)
				EngineDriver.SelectFighter(MeleeRoster.ByName(EngineFighter).Css);
		}

		public override void PreUpdate()
		{
			if (_tellMultiplayer && !Terraria.Main.gameMenu && Player.whoAmI == Terraria.Main.myPlayer) // tv-tell
			{
				_tellMultiplayer = false;
				TellVisit(TerrarianVisit.MultiplayerNotice);
			}
			// The select screens do not pause Terraria, so the player would stand there
			// defenceless while choosing. Found the hard way: a zombie killed the test run.
			// Stage select shares the return: EngineDriver.PreUpdate must not read this pad or step.
			if ((CharacterSelectSystem.IsOpen || StageFighterPad.Blocked(StageSelectSystem.IsOpen)) && !TerrarianSelected)
			{
				Player.immune = true;
				Player.immuneTime = 2;
				Player.statLife = Player.statLifeMax2;
				return;
			}

			if (!MeleeModeActive)
			{
				if (TerrarianSelected && EngineConfig.Enabled) EngineDriver.StepCompanions(Player);
				return;
			}

			// Terraria has the player: touch nothing, not even its health, so death,
			// respawn and saving all behave the way the host expects.
			if (HostOwnsMovement)
			{
				Movement.Release();
				Attack.Cancel();
				// Engine partners do not wait for him (lote GG). A death is not this: the death rule answers it first.
				if (EngineConfig.Enabled && !Player.dead) EngineDriver.HoldLocal(Player);
				return;
			}

			// Pin health: percent is the resource, Terraria's HP must never decide anything.
			Player.statLife = Player.statLifeMax2;

			// Native engine hook (docs/ENGINE_BRIDGE.md). Off by default: then nothing in Common/Engine runs.
			FirstRunNotice.ShowSetupIfMissing();
			if (EngineConfig.Enabled && EngineDriver.PreUpdate(this))
				return;
			if (EngineDriver.NeverPlayed && StandInForTheEngine()) // tv-engine
				return;

			// The C# engine reads generated tables. Without them it must not run on zeros.
			if (!GeneratedTables.FallbackReady)
			{
				string line = GeneratedTables.ConsumeLog();
				if (line != null)
					Mod.Logger.Warn(line);
				return;
			}

			// One read of the pad per frame, before any rule looks at it. Melee's order
			// is animation, input, then physics, and the stick timers have to be updated
			// before anything asks "did this axis just cross?".
			Input.Step(MeleeControls.Read(Player), inHitlag: HitlagFrames > 0);

			// Hitlag: everything freezes. Melee holds both fighters in place on contact.
			if (HitlagFrames > 0)
			{
				HitlagFrames--;
				Player.velocity = Vector2.Zero;
				Player.gravity = 0f;
				// Rattle in place rather than simply stopping: the shake is most of what
				// sells the hit, and Melee does it to both fighters.
				HitlagOffset = LaunchState.HitlagShake(HitlagFrames, _lastHitDamage);
				SetClip(MeleeAnimMap.Hurt);
				return;
			}
			HitlagOffset = Vector2.Zero;

			bool grounded = Collision.SolidCollision(
				Player.position + new Vector2(0f, 1f), Player.width, Player.height);

			// Water. Melee has no swimming, so this is Ultimate's: buoyancy instead of
			// gravity, and a timer that runs out faster the higher your percent is.
			if (Player.wet && !Player.honeyWet)
			{
				Water.Enter();
				bool up = Input.Y > MeleeCommon.WalkStickThreshold;
				// Terraria owns the breath counter; the mod only reads its verdict.
				float v = Water.Step(Movement.VY, Player.breath <= 0, up);
				Movement.SetVelocity(Movement.VX, v);
				Launch.Clear();

				// Out of air: percent instead of a stock. Drowning should hurt, not end
				// the match the moment you touch a lake.
				Percent += Water.PercentThisFrame;
			}
			else if (Water.InWater)
			{
				Water.Exit();
			}

			// The tumble rotation only belongs to a launch. Left set, the sprite stays
			// lying on its side after landing.
			if (!IsLaunched)
				TumbleRotation = 0f;

			if (IsLaunched)
			{
				// A fighter driven into a wall keeps being handed the same velocity every
				// frame while Terraria's collision cancels it, and the physics locks up.
				// Melee does something specific here -- ftCo_800C7CA0 reflects the
				// knockback off the wall normal, spawns an effect and shakes the camera
				// (the DownReflect state) -- and that is worth building properly. Until
				// then the launch simply ends on contact, which at least unsticks it.
				bool blocked = Player.velocity.LengthSquared() < 0.01f
				               && Player.oldVelocity.LengthSquared() > 1f;

				if (blocked || (grounded && Launch.TotalY <= 0f))
				{
					// Teched: the fighter rolls out intangible instead of bouncing.
					if (grounded && _techWindow > 0 && Tumbling)
					{
						Vector2 st = MeleeMovement.ReadStickStatic(Player);
						string tech = DefenseInput.PickTech(st, ceiling: false, wall: false);
						MeleeAction ta = ActionRegistry.Get(SelectedFighterName, tech);
						if (ta != null)
							Defense.Begin(DefenseState.Kind.Tech, ta);
					}

					Launch.Land();
					Movement.Reset();
					TumbleRotation = 0f;
					_techWindow = 0;
				}
				else
				{
					// Only once hitstun is over does the fighter get to influence the
					// flight -- that gap is what makes recovery a skill.
					float drift = HitstunFrames > 0 ? 0f : Input.X;
					Launch.Step(Fighter.Attributes, drift, fastFall: false);
					TumbleRotation = Launch.TumbleRotation(Movement.Facing);
				}
			}

			if (HitstunFrames > 0)
			{
				HitstunFrames--;
				if (HitstunFrames == 0)
					Tumbling = false;

				// Melee lets you tech the landing if you press shield just before you
				// hit something while in hitstun. Pressing early locks you out, which is
				// why the window is short and why it is a skill.
				if (_techWindow > 0) _techWindow--;
				if (Input.JustPressed(PadButton.LR) && _techWindow <= 0)
					_techWindow = DefenseInput.TechWindow;
			}
			else
			{
				_techWindow = 0;
			}

			if (!IsLaunched && HitstunFrames <= 0)
			{
				if (grounded && !_wasGrounded)
					OnTouchdown();

				// L-cancel: pressing shield in the ~7 frames before touchdown.
				if (LCancelWindow > 0) LCancelWindow--;
				// Melee's window is 7 frames, from the game's own data.
				if (!grounded && Input.JustPressed(PadButton.LR))
					LCancelWindow = MeleeCommon.LCancelWindow;

				if (_jabWindow > 0) _jabWindow--;
				else if (!Attack.Active) _jabStage = 0;

				if (!UpdateDefense(grounded))
				{
					ReadAttackInput(grounded);
					bool held = Input.IsHeld(PadButton.A);
					Attack.Update(Player, Fighter, grounded, held);
					Movement.Update(Player, Fighter, grounded, Input,
					                Attack.Active || Defense.Shielding);
				}
			}
			_wasGrounded = grounded;

			UpdateAnimation();

			// Melee's death rule: you die by leaving the stage, at any percent.
			if (BlastZone.IsOut(Player.Center))
				KO(BlastZone.Side(Player.Center));
			else if (ModContent.GetInstance<Modes.ModesConfig>().PercentKO && Percent >= ModContent.GetInstance<Modes.ModesConfig>().PercentKOThreshold)
				KO("percent");
		}

		/// <summary>
		/// Writes the fighter's velocity after Terraria has finished computing its own run
		/// speeds and before it moves the player. Doing it in PreUpdate is too early:
		/// UpdateEquips recomputes maxRunSpeed and accessories put it back.
		/// </summary>
		public override void PostUpdateRunSpeeds()
		{
			// After CopyInto and SetControls, before Terraria moves the player. PreUpdate is too early:
			// CopyInto puts the pad back, and this hook is where run speed and velocity are still ours.
			if (TerrarianPick.HoldDuringReady(TerrarianSelected, CssMatchStart.TerrarianHeld))
			{
				Player.velocity = Vector2.Zero;
				MeleeMovement.SuppressHostMovement(Player);
				return;
			}

			if (!MeleeModeActive || CharacterSelectSystem.IsOpen || HostOwnsMovement)
				return;

			// Native engine hook (docs/ENGINE_BRIDGE.md): the engine writes the position.
			if (EngineConfig.Enabled && EngineDriver.PostUpdateRunSpeeds(this))
				return;

			if (HitlagFrames > 0)
			{
				Player.velocity = Vector2.Zero;
				MeleeMovement.SuppressHostMovement(Player);
				return;
			}

			if (IsLaunched || HitstunFrames > 0)
			{
				if (IsLaunched)
					Player.velocity = new Vector2(
						MeleeUnits.Px(Launch.TotalX),
						MeleeUnits.Px(-Launch.TotalY));   // Terraria's +Y points down
				MeleeMovement.SuppressHostMovement(Player);
				return;
			}

			Movement.Apply(Player);
		}

		/// <summary>
		/// End of the player's update (after Terraria's collision, item use and frame): with the native engine the rectangle goes
		/// back onto the engine's feet if Terraria nudged it (EngineDriver.PostUpdate), so the camera, NPC contact and traps
		/// all see the fighter where the engine put it. Terraria's movement gate always closes here.
		/// </summary>
		public override void PostUpdate()
		{
			if (MeleeModeActive && EngineConfig.Enabled && !HostOwnsMovement)
				EngineDriver.PostUpdate(this);
			else
				Camera.HostMovementGate.End();
		}

		/// <summary>
		/// Terraria's contact damage, gated behind the enemy's swing.
		///
		/// In Smash, bumping into someone does nothing: damage comes from a hitbox that
		/// is live on particular frames. Terraria instead makes an enemy's whole body a
		/// permanent hitbox, so you take damage on the first frame of contact and keep
		/// taking it -- which left no window to attack into and none to grab into.
		///
		/// So an enemy can only hurt the fighter during the Active phase of its swing.
		/// Startup is the frames to read it in, Recovery is the punish window, and a
		/// grabbed enemy cannot hurt anyone at all. See NpcSwing for where the frame
		/// counts come from.
		/// </summary>
		public override bool CanBeHitByNPC(NPC npc, ref int cooldownSlot)
		{
			if (!MeleeModeActive)
				return true;                       // outside a match, Terraria's rules

			if (Defense.Intangible || Grab.Target == npc.whoAmI || Combat.NpcGrab.IsHeld(npc.whoAmI) || Combat.NpcBury.IsBuried(npc.whoAmI))
				return false;   // a held enemy (the engine's grab, R16; swallowed, R15/U05) or a buried one (U12) cannot hurt anyone either

			if (Combat.DeflectOrbNpc.IsReflected(npc))
				return false;   // g78: a reflected orb is the fighter's now; it must not also connect as the enemy's shot

			return NpcSwing.CanHurt(npc.whoAmI);
		}

		/// <summary>How far in front the fighter can reach to grab, in pixels.</summary>
		private float GrabReachPixels => Player.width * 0.5f + MeleeUnits.Px(6f);

		/// <summary>The fighter's own height in pixels, which caps what it can pick up.</summary>
		private float FighterHeightPixels => Fighter.FrameHeight;

		/// <summary>
		/// One frame of a grab. Returns true when it has taken the frame.
		///
		/// The shape is Smash's, not Terraria's: while an enemy is held it is frozen and
		/// its AI is off, the fighter can pummel it with the attack button, and a
		/// direction plus attack throws it. If neither happens the enemy shakes free on
		/// its own after three seconds -- which is why the hold cannot simply be the
		/// Catch animation's length.
		/// </summary>
		private bool UpdateGrab(Vector2 stick)
		{
			if (Grab.Throwing)
			{
				Movement.SetVelocity(0f, 0f);
				Grab.UpdateThrow(Player, Fighter);
				return true;
			}

			if (!Grab.UpdateHold(Player, GrabReachPixels))
				return false;                 // it died, or shook free

			// Three seconds and the enemy is out. Melee scales the mash-out with the
			// victim's percent; a Terraria NPC has no percent, so it is a flat timer
			// (PARITY.md).
			if (Grab.HeldFrames >= GrabState.EscapeFrames)
			{
				Grab.Release();
				return false;
			}

			Movement.SetVelocity(0f, 0f);

			if (Input.JustPressed(PadButton.A))
			{
				// A direction decides between the four throws; no direction pummels.
				string want = null;
				if (stick.Y >= Combat.MeleeCommon.SpecialUpDownThreshold) want = "ThrowUp";
				else if (stick.Y <= -Combat.MeleeCommon.SpecialUpDownThreshold) want = "ThrowDown";
				else if (Math.Abs(stick.X) >= Combat.MeleeCommon.SpecialSideThreshold)
					want = Math.Sign(stick.X) == Movement.Facing ? "ThrowForward" : "ThrowBack";

				if (want != null)
				{
					MeleeAction t = ActionRegistry.Get(SelectedFighterName, want);
					if (t != null) Grab.BeginThrow(t);
				}
				else
				{
					Grab.Pummel(Player, ActionRegistry.Get(SelectedFighterName, "Pummel"));
				}
			}

			return true;
		}

		/// <summary>
		/// Shield, rolls, dodges, grabs and crouching. Returns true when it has taken the
		/// frame, meaning attacks and movement do not also run.
		/// </summary>
		private bool UpdateDefense(bool grounded)
		{
			var stick = new Vector2(Input.X, Input.Y);
			bool shield = DefenseInput.ShieldHeld(Input);

			Defense.UpdateShield(shield && grounded && !Attack.Active);

			// A grab in progress owns the frame before anything else looks at the input.
			// It has to: the enemy is frozen in the fighter's hand, and letting the
			// shield or an attack run first would drop it on the floor mid-hold.
			if (Grab.Active && UpdateGrab(stick))
				return true;

			// Something is already running: step it and keep control.
			if (Defense.Busy)
			{
				Vector2? v = Defense.Step(Fighter.Attributes, Movement.Facing);
				if (v.HasValue)
					Movement.SetVelocity(v.Value.X, v.Value.Y);
				Player.immune = Defense.Intangible;
				if (Defense.Intangible) Player.immuneTime = 2;
				return true;
			}

			if (Defense.ShieldBrokenFrames > 0)
				return true;        // stunned, nothing to do

			if (Attack.Active)
				return false;

			bool atk = Input.IsHeld(PadButton.A);
			bool atkPress = Input.JustPressed(PadButton.A);

			if (shield)
			{
				string want = DefenseInput.Pick(Input, grounded, atkPress);
				want = DefenseInput.ResolveRoll(want, stick.X, Movement.Facing);
				MeleeAction a = want == null
					? null : ActionRegistry.Get(SelectedFighterName, want);

				if (a != null && (want != "AirDodge" || Movement.JumpsUsed <= Fighter.AirJumps))
				{
					switch (want)
					{
						case "AirDodge":
							Defense.BeginAirDodge(a, stick.X, stick.Y);
							break;
						case "Grab":
							Defense.Begin(DefenseState.Kind.Grab, a);
							// The Catch animation plays either way -- a whiffed grab is
							// a real part of Smash, and the recovery is the punish
							// window. If something grabbable is in range it gets held.
							int victim = GrabState.FindTarget(
								Player, GrabReachPixels, FighterHeightPixels);
							if (victim >= 0) Grab.Grab(victim);
							break;
						case "SpotDodge":
							Defense.Begin(DefenseState.Kind.SpotDodge, a);
							break;
						default:
							Defense.Begin(DefenseState.Kind.Roll, a,
							              backward: want == "RollBack");
							break;
					}
					_atkHeld = atk;
					return true;
				}

				// Plain shield: stand still and block.
				if (grounded)
				{
					Movement.SetVelocity(0f, 0f);
					return true;
				}
			}

			// Crouch: down, grounded, and nothing else asked for.
			//
			// "Nothing else" has to include the attack button. Holding down IS how you
			// ask for a down tilt and a down smash, so a crouch that swallows the frame
			// makes both unreachable -- which is exactly what the first scripted run
			// showed: dtilt, dsmash and down-B never came out at all.
			if (grounded && stick.Y < -MeleeCommon.CrouchThreshold && !shield && !atkPress
			    && Math.Abs(stick.X) < MeleeCommon.WalkThreshold)
			{
				MeleeAction c = ActionRegistry.Get(SelectedFighterName, "Crouch");
				if (c != null)
				{
					Defense.Current = DefenseState.Kind.Crouch;
					Defense.Action = c;
					Movement.SetVelocity(0f, 0f);
					return true;
				}
			}
			if (Defense.Current == DefenseState.Kind.Crouch)
				Defense.Cancel();

			return false;
		}

		/// <summary>Landing: charge the aerial's landing lag, halved by an L-cancel.</summary>
		private void OnTouchdown()
		{
			int lag = Fighter.Attributes.NormalLandingLag;
			if (Attack.Active)
			{
				lag = Attack.Current.Name switch
				{
					"Nair" => Fighter.Attributes.NairLandingLag,
					"Fair" => Fighter.Attributes.FairLandingLag,
					"Bair" => Fighter.Attributes.BairLandingLag,
					"Uair" => Fighter.Attributes.UairLandingLag,
					"Dair" => Fighter.Attributes.DairLandingLag,
					_ => Fighter.Attributes.NormalLandingLag,
				};
				if (LCancelWindow > 0) lag /= 2;   // L-cancel halves it, exactly as in Melee
				Attack.Cancel();
			}
			Movement.OnLand(Fighter.Attributes, lag);
		}

		private void ReadAttackInput(bool grounded)
		{
			bool atk = Input.IsHeld(PadButton.A);
			bool spc = Input.IsHeld(PadButton.B);
			bool atkPress = Input.JustPressed(PadButton.A);
			bool spcPress = Input.JustPressed(PadButton.B);
			_atkHeld = atk; _spcHeld = spc;

			if (Attack.Active || Movement.LandingLagFrames > 0)
				return;
			if (!atkPress && !spcPress)
				return;

			bool dashing = grounded &&
				(Movement.State == MoveState.Dash || Movement.State == MoveState.Run);
			string name = AttackState.PickMove(Player, grounded, spcPress, Input, dashing);

			// Jab chain: a neutral attack inside the followup window advances the chain.
			if (name == "Jab1" && _jabWindow > 0)
			{
				_jabStage = Math.Min(_jabStage + 1, 2);
				name = _jabStage == 1 ? "Jab2" : "Jab3";
			}
			else if (name == "Jab1")
			{
				_jabStage = 0;
			}

			MeleeMove mv = MoveRegistry.Get(SelectedFighterName, name);
			if (mv == null)
				return;

			Attack.Begin(mv);

			if (name == "Jab1") _jabWindow = Fighter.Attributes.Jab2Window;
			else if (name == "Jab2") _jabWindow = Fighter.Attributes.Jab3Window;
			else _jabWindow = 0;
		}

		/// <summary>
		/// Blast-zone KO. Spends a stock and resets percent, exactly like losing a stock in
		/// Melee. Only when the last stock is gone does the player actually die.
		/// </summary>
		public void KO(string side = "blast zone")
		{
			JustKOd = true;
			if (!InfiniteStocks)
				Stocks--;

			if (Stocks <= 0)
			{
				Stocks = 0;
				MeleeModeActive = false;
				Movement.Release();
				Player.KillMe(Terraria.DataStructures.PlayerDeathReason.ByCustomReason(
					Terraria.Localization.NetworkText.FromLiteral(
						Player.name + " ran out of stocks.")), 9999.0, 0);
				return;
			}

			Percent = 0f;
			HitstunFrames = 0;
			HitlagFrames = 0;
			Launch.Clear();
			Tumbling = false;
			TumbleRotation = 0f;

			// Respawn at the world spawn, invulnerable for a moment, like a Melee respawn platform.
			Player.Center = new Vector2(Main.spawnTileX * 16f, Main.spawnTileY * 16f - 64f);
			Player.velocity = Vector2.Zero;
			Player.immune = true;
			Player.immuneTime = 120;

			Movement.Reset();
			Defense.Reset();
			TumbleRotation = 0f;
			BlastZone.PlaceAt(Player.Center);
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[ko] " + side + ": " + Stocks + " stock(s) left");
		}

		private void SetClip(string clip)
		{
			if (clip != _lastClip)
			{
				_lastClip = clip;
				_animTime = 0f;
			}
			AnimClipName = clip;
		}

		/// <summary>
		/// Picks the sheet and the cell inside it.
		///
		/// During an attack the clip is that move's own action and the cell follows the
		/// move's frame counter, so the sprite and the hitbox windows line up. Otherwise
		/// the clip comes from the movement state. Either way the cell advances at the
		/// source animation's own rate -- a 50-frame idle sampled into 8 cells holds each
		/// cell for 6.25 frames -- which is what keeps the animation at Melee's speed.
		/// </summary>
		private void UpdateAnimation()
		{
			Fighter f = Fighter;

			if (Attack.Active)
			{
				string want = f.HasClip(Attack.Current.Clip)
					? Attack.Current.Clip : MeleeAnimMap.Idle;
				SetClip(want);

				AnimClip clip = f.Clip(want);
				int cells = Math.Max(1, clip.Frames);
				// Spread the sheet across the source animation, not across the FAF: Melee
				// cuts the animation short at the interrupt frame rather than speeding it up.
				float per = Math.Max(1f, (float)Attack.Current.AnimFrames / cells);
				AnimFrame = Math.Clamp((int)(Attack.Frame / per), 0, cells - 1);
				return;
			}

			if (Defense.Action != null && (Defense.Busy
			                               || Defense.Current == DefenseState.Kind.Crouch))
			{
				string da = Defense.Action.Clip;
				SetClip(f.HasClip(da) ? da : MeleeAnimMap.Idle);
				AnimClip dc = f.Clip(AnimClipName);
				int dcells = Math.Max(1, dc.Frames);
				float dper = Math.Max(1f, (float)Math.Max(1, Defense.Action.Total) / dcells);
				AnimFrame = Math.Clamp((int)(Defense.Frame / dper), 0, dcells - 1);
				return;
			}

			if (Defense.Shielding)
			{
				SetClip(f.HasClip(MeleeAnimMap.Shield) ? MeleeAnimMap.Shield : MeleeAnimMap.Idle);
				AdvanceClip(f, 1f, loop: true);
				return;
			}

			if (Water.InWater)
			{
				// Melee has no swim animation to extract, so the closest existing ones
				// stand in: the flailing damage pose while panicking, the fall otherwise.
				string swim = Water.Drowning ? MeleeAnimMap.Hurt : MeleeAnimMap.Fall;
				SetClip(f.HasClip(swim) ? swim : MeleeAnimMap.Idle);
				AdvanceClip(f, 1f, loop: true);
				return;
			}

			if (IsLaunched && Tumbling)
			{
				// Melee has a whole family of fly states chosen by the launch angle, plus
				// the rolling one. Picking by angle is what makes a spike read as a spike.
				string fly = MeleeAnimMap.ForLaunch(Launch.TotalX, Launch.TotalY);
				SetClip(f.HasClip(fly) ? fly : MeleeAnimMap.Hurt);
				AdvanceClip(f, 1f, loop: true);
				return;
			}

			if (HitstunFrames > 0 || IsLaunched)
			{
				SetClip(f.HasClip(MeleeAnimMap.Hurt) ? MeleeAnimMap.Hurt : MeleeAnimMap.Idle);
				AdvanceClip(f, 1f, loop: false);
				return;
			}

			bool rising = Movement.VY > 0f;
			string state = MeleeAnimMap.ForState(Movement.State, rising);
			SetClip(f.HasClip(state) ? state : MeleeAnimMap.Idle);

			// Walking and running scale the animation with speed, as Melee does.
			float rate = 1f;
			if (Movement.State == MoveState.Walk)
			{
				float max = Math.Max(0.01f, f.Attributes.MaxWalkSpeed);
				rate = Math.Clamp(Math.Abs(Movement.VX) / max, 0.25f, 1.5f);
			}
			else if (Movement.State == MoveState.Run || Movement.State == MoveState.Dash)
			{
				rate = f.Attributes.RunAnimationScale <= 0f ? 1f : f.Attributes.RunAnimationScale;
			}

			AdvanceClip(f, rate, MeleeAnimMap.Loops(AnimClipName));
		}

		private void AdvanceClip(Fighter f, float rate, bool loop)
		{
			AnimClip clip = f.Clip(AnimClipName);
			int cells = Math.Max(1, clip.Frames);
			float per = Math.Max(1f, clip.FramesPerCell);

			_animTime += rate;
			int cell = (int)(_animTime / per);
			AnimFrame = loop ? cell % cells : Math.Min(cell, cells - 1);
		}

		/// <summary>
		/// Forces the drawn equip slots to our blank textures. Combined with the ArmorIDs
		/// flags in FighterAppearanceSystem this erases the vanilla body without the player
		/// having to equip anything. Only while the 3D fighter is shown (FighterRenderer.ShowsFighter): when it cannot
		/// be (multiplayer, the engine off or given up, no model...), the Terraria player stays visible, and the chat
		/// says why once.
		/// </summary>
		public override void FrameEffects()
		{
			if (!MeleeModeActive || FighterAppearanceSystem.BodySlot < 0 || !FighterRenderer.ShowsFighter(Player))
				return;

			Player.head = FighterAppearanceSystem.HeadSlot;
			Player.body = FighterAppearanceSystem.BodySlot;
			Player.legs = FighterAppearanceSystem.LegsSlot;
		}

		public override void SetControls()
		{
			// CopyInto has already written the pad. Clearing here is what stops movement and item use.
			if (TerrarianPick.HoldDuringReady(TerrarianSelected, CssMatchStart.TerrarianHeld))
			{
				HoldTerrarianDuringReady();
				return;
			}

			if (!MeleeModeActive || HostOwnsMovement)
				return;

			// Hitstun ends before the launch does, exactly as in Melee -- you get control
			// back while still flying, which is what makes recovery and teching a skill.
			if (HitlagFrames > 0 || HitstunFrames > 0)
			{
				Player.controlLeft = false;
				Player.controlRight = false;
				Player.controlJump = false;
				Player.controlDown = false;
				Player.controlUp = false;
				Player.controlUseItem = false;
				Player.controlUseTile = false;
			}
		}

		/// <summary>
		/// Incoming damage.
		///
		/// SUBSTITUTION: a Terraria NPC carries no Melee hitbox, so there are no real base
		/// knockback, growth or angle values to read. Until NPCs are given Melee hitboxes
		/// these stand in, and the result is honest about the formula, not about the move.
		/// Listed in PARITY.md.
		/// </summary>
		public override void OnHurt(Player.HurtInfo info)
		{
			if (!MeleeModeActive || HostOwnsMovement)
				return;

			float damage = info.SourceDamage;

			// A raised shield eats the hit: no percent, no knockback, just shieldstun.
			if (Defense.Shielding)
			{
				Defense.AbsorbHit(damage, 0f);
				Player.statLife = Player.statLifeMax2;
				return;
			}

			// Intangible frames from a roll, a dodge or a tech.
			if (Defense.Intangible)
			{
				Player.statLife = Player.statLifeMax2;
				return;
			}

			// Percent rises first: Melee computes knockback from the percent AFTER the hit.
			Percent += damage;

			const float baseKnockback = 10f;
			const float knockbackGrowth = 100f;

			float kb = KnockbackMath.Knockback(
				Percent, damage, Fighter.Weight, baseKnockback, knockbackGrowth,
				weightSetKnockback: 0f,
				mode: KnockbackMath.DamageMode.Percent,
				crouching: Defense.Current == DefenseState.Kind.Crouch);

			HitstunFrames = KnockbackMath.Hitstun(kb);
			HitlagFrames = KnockbackMath.Hitlag(damage);
			_lastHitDamage = damage;
			Tumbling = kb >= KnockbackMath.TumbleThreshold;

			// Sakurai angle against an airborne target, standing in for a real hitbox angle.
			float launchAngle = KnockbackMath.AngleToRadians(44f);

			Vector2 di = ReadDirectionalInput();
			launchAngle = KnockbackMath.ApplyDI(launchAngle, di.X, di.Y);

			int dir = info.HitDirection == 0 ? 1 : Math.Sign(info.HitDirection);

			// Melee keeps the momentum the fighter already had and adds the knockback to
			// it, rather than replacing it.
			Launch.Begin(launchAngle, dir, kb, Movement.VX, Movement.VY);
			Movement.Reset();
		}

		/// <summary>Below this stick magnitude we treat the input as centred.</summary>
		private const float StickDeadzone = 0.2f;

		/// <summary>
		/// Reads the DI input. Prefers the analog stick, because Melee DI depends on the
		/// exact angle of the stick -- collapsing it to 8 directions throws away most of
		/// the mechanic. Falls back to the digital controls for keyboard players.
		/// Returned in maths orientation: +Y is up.
		/// </summary>
		private Vector2 ReadDirectionalInput()
		{
			// Melee samples the stick once, at the end of hitlag, and the angle is what
			// matters -- so the processed value is exactly the right thing to read.
			return new Vector2(Input.X, Input.Y);
		}

		public void LoseStock()
		{
			Stocks--;
			Percent = 0f;
			HitstunFrames = 0;
			HitlagFrames = 0;
			Launch.Clear();
			Tumbling = false;
		}
	}
}
