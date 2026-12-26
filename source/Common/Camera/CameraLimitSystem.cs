// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:g6-camera-viewport (N13): in Terrasmash (no arena anchor, the follow camera) with two or more HUMAN players, once the
	/// camera is at its limit a player who keeps leaving the picture is shown in the off-screen magnifier and KO'd as a blast zone
	/// would. The decision is <see cref="CameraLimitArbiter"/>'s (Terraria-free), sampled ONCE per engine step (EngineDriver.AfterStep,
	/// after MeleeCameraSystem read the step's camera) on the canonical clock (the engine frame). The picture is the viewport contract's
	/// game area (the last draw's final transform) in engine units; the body boxes are the renderer's (the same ones the host view
	/// gives the engine); "the camera at its limit" is a fighter out of the picture the camera is CONVERGING to as well (the step's CObj
	/// moved by target - current of the game camera from mtb_read_camera, quake and translation kept: beyond the stage camera bounds or
	/// the zoom limit the camera has nothing left to do for it; a fighter the camera is still catching up with is not KO'd).
	/// THE KO SEAM (<see cref="CameraKoSeam"/>, correction R2): the native WOF command of MTB v2.36 (mtb_queue_wof, death_reason 11)
	/// with no displacement: the engine itself runs the ORIGINAL death at its next step (stamina rules: HP 0, fn_800C8E74 and
	/// ftCo_800C8D00, the collapse, stamina_dead; stock rules: ftCo_800D3BC8, DeadDown) with no hit, so no shield, dodge, invincibility
	/// or hit arbitration can refuse it, exactly as a blast zone cannot be refused. The existing lifecycle (TerrasmashSystem.AfterStep,
	/// LocalRespawn.NearPartners; task g8-lifecycle's 3 s clock and last-standing rules) answers that death as any other engine KO:
	/// nothing here respawns, moves or eliminates a fighter, and no native export was added.
	/// agent:ans-camera: row 42, the KO also plays Melee's blast-zone explosion at the visible edge it went through (<see cref="Explode"/>,
	/// the optional export mtb_spawn_ko_effect); row 43, the fairness rule of CameraLimitArbiter (seniority kept across respawns,
	/// ties KO'd together; round 2, answer 117: unless that takes everybody still standing, then nobody falls until the tie breaks);
	/// row 23, the picture is what the player sees (the whole screen exploring, no bars).
	/// </summary>
	public sealed class CameraLimitSystem : ModSystem
	{
		private static readonly CameraLimitArbiter Arbiter = new();
		private static readonly KoEffectPolicy.Once Spawned = new();
		private static readonly CameraLimitSlot[] Slots = new CameraLimitSlot[4];
		private static readonly HashSet<string> Said = new();
		private static bool _hooked;

		/// <summary>Bit slot = a human fighter out of the game area this step (Terrasmash, 2+ humans): the magnifier draws its bubble.</summary>
		public static int OffscreenBits { get; private set; }

		/// <summary>True while the camera-limit rule is in force (the last sample's gate): MeleeCameraSystem then uses Melee's canonical
		/// zoom while exploring, since the magnifier shows whoever leaves the picture. g52: the black bars do not read this flag.</summary>
		public static bool Active { get; private set; }

		/// <summary>KOs this system asked of the seam since the world opened.</summary>
		public static int KOs { get; private set; }

		/// <summary>A new engine session must be allowed to spawn its first camera-limit KO. The token otherwise survives a give-up.</summary>
		public static void ReleaseFighter() => Spawned.Clear();

		/// <summary>The arbiter's rules (the named parameters of D26; CameraLimitRules.Default).</summary>
		public static CameraLimitRules Rules
		{
			get => Arbiter.Rules;
			set => Arbiter.Rules = value;
		}

		private static CameraConfig Config => ModContent.GetInstance<CameraConfig>();

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[camera limit] " + m);

		private static void LogOnce(string key, string m)
		{
			if (Said.Add(key)) Log(m);
		}

		public override void PostSetupContent()
		{
			if (Main.dedServ)
				return;
			// After MeleeCameraSystem's (Load): its OnAfterStep has read this step's camera when this one samples.
			EngineDriver.AfterStep += OnAfterStep;
			_hooked = true;
		}

		public override void Unload()
		{
			if (_hooked)
				EngineDriver.AfterStep -= OnAfterStep;
			_hooked = false;
			Arbiter.Reset();
			Spawned.Clear();
			OffscreenBits = 0;
			Active = false;
		}

		public override void OnWorldLoad()
		{
			Arbiter.Reset();
			Spawned.Clear();
			OffscreenBits = 0;
			Active = false;
			KOs = 0;
			Said.Clear();
		}

		public override void OnWorldUnload()
		{
			Arbiter.Reset();
			Spawned.Clear();
			OffscreenBits = 0;
			Active = false;
		}

		private static void OnAfterStep(Player p, EngineSession s)
		{
			try
			{
				Sample(p, s);
			}
			catch (Exception e)
			{
				OffscreenBits = 0;
				Active = false;
				Arbiter.Reset();
				Spawned.Clear();
				LogOnce("fail", "the camera-limit sample failed (no camera-limit KO this step): " + e.Message);
			}
		}

		/// <summary>Terrasmash, no anchor, the follow camera, the host view, the option on, and two or more human players.</summary>
		private static bool Enabled(Player p, EngineSession s, out int humans)
		{
			humans = 0;
			if (s?.Mesh == null || p == null || !p.active || Main.gameMenu || Main.dedServ || Main.netMode != NetmodeID.SinglePlayer)
				return false;
			CameraConfig cfg = Config;
			if (cfg == null || !cfg.CameraLimitKO || !cfg.UseMeleeCamera)
				return false;
			if (TerrasmashSystem.Mode != TerrasmashMode.Terrasmash || MeleeModes.AnchorActive)
				return false;   // the arena's own blast zones KO there
			if (!MeleeCameraSystem.Following || !HostVisibility.UsesHostView)
				return false;
			if (!p.GetModPlayer<MeleePlayer>().MeleeModeActive || !EngineDriver.Active(p) || s.LocalDetached || !s.HasFighter)
				return false;
			humans = 1;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
				if (s.IsHuman(slot))
					humans++;
			return humans >= 2;
		}

		private static void Sample(Player p, EngineSession s)
		{
			var input = new CameraLimitInput { Slots = Slots };
			input.Enabled = Enabled(p, s, out _);
			Active = input.Enabled;
			if (!input.Enabled)
			{
				Arbiter.Step(input);
				OffscreenBits = 0;
				return;
			}
			ViewportContract c = ViewportContract.Current;
			CameraSnapshot snap = MeleeCameraSystem.StepSnapshot;
			// The epoch of the camera system itself (B2: the contract's is published one draw later, a teleport or key G would be
			// seen a sample late). agent:ans-camera (row 43): the PICTURE epoch, which another player's respawn does not bump, so a
			// respawn never resets anybody's seniority (CameraLimitArbiter, the fairness rule).
			input.Epoch = MeleeCameraSystem.PictureEpoch;
			input.Spawn = s.Spawns;
			input.Frame = s.State.Frame;
			input.HaveViews = ViewportContract.Published && c.Valid && c.Active && snap.Valid && snap.Spawn == s.Spawns
			                  && c.OriginPxX == s.Mesh.OriginPxX && c.OriginPxY == s.Mesh.OriginPxY && TryViews(c, snap, ref input);
			bool modes = MeleeModesNative.TryBind();
			for (int k = 0; k < 4; k++)
			{
				ref CameraLimitSlot sl = ref Slots[k];
				sl = default;
				bool present = k == 0 ? s.HasFighter && !s.LocalDetached : s.IsHuman(k);
				if (!present)
					continue;
				MtbFighterState st = k == 0 ? s.State : s.OtherStates[k];
				if (st.Exists == 0)
					continue;
				sl.Present = true;
				bool alive = MagnifierMath.CanBeMagnified(st.ActionState);
				if (modes && MeleeModesNative.ReadSlotMatch(k, out MeleeModesNative.MtbSlotMatch sm) >= 0)
					alive &= sm.PlayerState == MeleeModesNative.StateAlive && sm.StaminaDead == 0;
				sl.Alive = alive;
				sl.Port = HudSystem.PortOf(k);
				sl.LifeEpoch = LocalParticipantRegistry.HandleOfSlot(k).LifeEpoch;
				sl.PosX = st.PosX;
				sl.PosY = st.PosY;
				if (FighterRenderer.TryGetFighterView(k, out RenderView v) && !v.Empty && v.HasBodyBounds && v.SessionSpawn == s.Spawns)
				{
					sl.HasBox = true;
					sl.Box = v.BodyBounds;
				}
			}
			input.OthersStanding = OthersStanding(s, modes);
			for (int k = 0; k < 4; k++)
				input.RespawnPending |= Slots[k].Present && !Slots[k].Alive && LocalRespawn.DeadSteps(k) >= 0;
			int first = Arbiter.Step(input);
			OffscreenBits = Arbiter.OffscreenBits;
			if (Arbiter.HeldMask != 0)
			{
				// agent:ans-camera (round 2, answer 117): the KO would take everybody still standing: nobody falls this sample (at most
				// CameraLimitRules.MaxHoldFrames). Review R1 finding 2: the text is built only when the hold starts or its mask changes
				// (CameraLimitArbiter.HoldBegan), never once per held sample.
				if (Arbiter.HoldBegan)
					Log(Arbiter.HoldText(input.Epoch, input.Frame));
				return;
			}
			if (first < 0)
				return;
			// agent:ans-camera (row 43): an exact tie selects every tied candidate (CameraLimitTie.Together): each is asked of the seam.
			int mask = Arbiter.SelectedMask;
			for (int slot = 0; slot < 4; slot++)
			{
				if ((mask & (1 << slot)) == 0)
					continue;
				CameraLimitArbiter.SlotState state = Arbiter.StateOf(slot);
				string why = $"camera limit: slot {slot} (P{Slots[slot].Port + 1}) out of the picture since engine frame {state.FirstExitFrame} " +
				             $"({state.OutsideRun} frames, {state.LimitRun} at the limit){(mask != 1 << slot ? $", tied with mask 0x{mask:X}" : "")}" +
				             $"{(Arbiter.HoldExpired ? $", held {Rules.MaxHoldFrames} frames as everybody still standing: falling together now" : "")}, " +
				             $"epoch {input.Epoch}, engine frame {input.Frame}";
				if (CameraKoSeam.Request(s, slot, input.Frame, out string refused))
				{
					KOs++;
					Arbiter.NoteKoAccepted(slot, input.Frame);
					Log($"KO #{KOs} queued (mtb_queue_wof, death reason {CameraKoSeam.DeathReason}): {why}");
					Explode(slot, in input);
				}
				else
				{
					Arbiter.NoteKoRefused(slot);
					LogOnce("refused:" + refused, $"KO not queued ({refused}): {why}");
				}
			}
		}

		/// <summary>agent:ans-camera (round 2, answer 117): the plan's CPU fighters still standing (they are players of the match too and
		/// not in the arbiter's human table). Never the hidden phantom of a grab (MeleeCore.HiddenSlot), never a fighter that is KO'd
		/// or waiting for its respawn.</summary>
		private static int OthersStanding(EngineSession s, bool modes)
		{
			int n = 0;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.IsDummy(slot) || s.IsHuman(slot) || MeleeCore.Hidden(slot))
					continue;
				MtbFighterState st = s.OtherStates[slot];
				if (st.Exists == 0 || !MagnifierMath.CanBeMagnified(st.ActionState))
					continue;
				if (modes && MeleeModesNative.ReadSlotMatch(slot, out MeleeModesNative.MtbSlotMatch sm) >= 0
				    && (sm.PlayerState != MeleeModesNative.StateAlive || sm.StaminaDead != 0))
					continue;
				n++;
			}
			return n;
		}

		/// <summary>
		/// agent:ans-camera (row 42, "con explosión de blast zone"): Melee's blast-zone explosion for a camera-limit KO, at the edge of the
		/// visible picture where the fighter left it (BlastZoneView.AtVisibleEdge: the magnifier's edge), turned as Melee turns it for
		/// that side, with the KO sound and quake. The death itself stays the engine's (CameraKoSeam). Needs the optional export
		/// mtb_spawn_ko_effect (KoEffectNative); without it nothing is drawn and client.log says so once.
		/// </summary>
		private static void Explode(int slot, in CameraLimitInput input)
		{
			CameraLimitSlot sl = Slots[slot];
			float x = sl.PosX, y = sl.PosY;
			if (sl.HasBox)
			{
				// the body box's centre, moved with the fighter since it was sampled (the rule CameraLimitArbiter.Outside uses)
				x = (sl.Box.Left + sl.Box.Right) * 0.5f + (sl.PosX - sl.Box.PosX);
				y = (sl.Box.Bottom + sl.Box.Top) * 0.5f + (sl.PosY - sl.Box.PosY);
			}
			KoSide side = BlastZoneView.SideOf(x, y, input.ViewLeft, input.ViewRight, input.ViewBottom, input.ViewTop);
			KoBlastSpot spot = BlastZoneView.AtVisibleEdge(x, y, side, input.ViewLeft, input.ViewRight, input.ViewBottom, input.ViewTop);
			if (!KoEffectNative.Available)
			{
				LogOnce("noeffect", $"this melee_core.dll has no {KoEffectNative.Export} (candidate MTB v2.49): the camera-limit KO plays the engine's " +
				                    $"death without the blast-zone explosion (it would be at {spot})");
				return;
			}
			uint minor = MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0 ? abi.Reserved0 : 0;
			if (!KoEffectPolicy.ShouldSpawn(Main.netMode != NetmodeID.SinglePlayer, minor, !Spawned.TryClaim(slot, sl.LifeEpoch, input.Frame)))
				return;
			int rc = KoEffectNative.Spawn(slot, spot, KoEffectNative.FlagSound | KoEffectNative.FlagQuake);
			if (rc < 0)
				LogOnce("effect" + rc, $"{KoEffectNative.Export} refused the explosion of slot {slot} ({MeleeCore.Describe(rc)}) at {spot}");
			else
				Log($"blast-zone explosion of slot {slot} at the visible edge: {spot}");
		}

		/// <summary>The shown picture and the one the camera is converging to, in engine units, from the contract and the step's camera.
		/// agent:ans-camera (row 23): the picture is what the player SEES (ViewportContract.Visible): exploring in Terrasmash there are no
		/// bars, so it is the whole screen, while the camera still fills the game area's height with Melee's view.</summary>
		private static bool TryViews(in ViewportContract c, in CameraSnapshot snap, ref CameraLimitInput i)
		{
			c.VisibleUnits(out i.ViewLeft, out i.ViewRight, out i.ViewBottom, out i.ViewTop);
			if (!(i.ViewLeft < i.ViewRight) || !(i.ViewBottom < i.ViewTop) || !float.IsFinite(i.ViewLeft) || !float.IsFinite(i.ViewRight)
			    || !float.IsFinite(i.ViewBottom) || !float.IsFinite(i.ViewTop))
				return false;
			MeleeCameraNative.MtbCameraState t = snap.State;
			if ((t.Flags & MeleeCameraNative.CamTransform) == 0)
			{
				LogOnce("notransform", "mtb_read_camera has no game_camera transform (MTB_CAM_TRANSFORM): the camera's limit cannot be read, no camera-limit KO");
				return false;
			}
			// The CObj the camera is heading to (B4): this step's CObj (translation and quake included) moved by target - current of
			// the game camera's eye, interest and fov.
			float dex = t.TargetPositionX - t.PositionX, dey = t.TargetPositionY - t.PositionY, dez = t.TargetPositionZ - t.PositionZ;
			float dix = t.TargetInterestX - t.InterestX, diy = t.TargetInterestY - t.InterestY, diz = t.TargetInterestZ - t.InterestZ;
			if (!float.IsFinite(dex) || !float.IsFinite(dey) || !float.IsFinite(dez) || !float.IsFinite(dix) || !float.IsFinite(diy) || !float.IsFinite(diz))
				return false;
			t.CobjEyeX += dex; t.CobjEyeY += dey; t.CobjEyeZ += dez;
			t.CobjInterestX += dix; t.CobjInterestY += diy; t.CobjInterestZ += diz;
			float dfov = t.TargetFov - t.Fov;
			if (float.IsFinite(dfov) && t.CobjFov + dfov > 0.01f && t.CobjFov + dfov < 179.9f)
				t.CobjFov += dfov;
			MeleeCameraMath.View v = MeleeCameraMath.ViewOf(t, 2);
			if (!v.Ok || c.Content.Height <= 0)
				return false;
			// The host fills the game area's height with the view's height; the picture shown is the visible rectangle at that scale
			// (row 23: the whole screen exploring, both centred on the backbuffer). Only as far as the screen's zoom limits allow
			// (CameraRig.Compute's own): under Terraria's minimum zoom (720p) the picture never gets as wide as Melee's framing, and a
			// target wider than it can ever show kept a fighter nobody could see from being KO'd. Never arena: exploring only.
			global::MeleeTerraria.Common.Multiplayer.PixelRect vis = c.Visible;
			double asked = c.Content.Height / (v.Height * CameraRig.PxPerUnit);
			double reach = CameraRig.ClampZoom(CameraRig.AskedZoom(Config?.ExplorationCamera != CameraConfig.ExplorationCameraKind.Terraria, asked,
				Main.ForcedMinimumZoom * Math.Clamp(Main.GameZoomTarget, 1f, 2f)), Main.ForcedMinimumZoom);
			double scale = asked / reach;
			double w = v.Height * scale * vis.Width / c.Content.Height, h = v.Height * scale * vis.Height / c.Content.Height;
			i.TargetLeft = (float)(v.CenterX - w * 0.5);
			i.TargetRight = (float)(v.CenterX + w * 0.5);
			i.TargetBottom = (float)(v.CenterY - h * 0.5);
			i.TargetTop = (float)(v.CenterY + h * 0.5);
			return float.IsFinite(i.TargetLeft) && float.IsFinite(i.TargetRight) && float.IsFinite(i.TargetBottom) && float.IsFinite(i.TargetTop);
		}
	}

	/// <summary>
	/// THE INTEGRATION SEAM of the camera-limit KO (N13) with the lifecycle, correction R2: the native WOF command (MTB v2.36,
	/// mtb_queue_wof; Common/Combat/NpcTargetWofNative.cs, the binding the Wall of Flesh bridge already uses) with flags 1, no
	/// displacement and death_reason 11 ("distance"), queued right after the step for the engine's next step (frame = the step's
	/// frame, as mtb_wof.c requires). mtbw_before_step then runs the game's own death for that slot: with stamina rules HP goes to 0 and
	/// ftCo_800C8D00 collapses the fighter (fp->stamina_dead, which mtb_read_slot_match reports); with stock rules ftCo_800D3BC8
	/// (DeadDown). No hit is involved: shields, dodges, invincibility, the hit bridge's arbitration and immunity windows cannot refuse it,
	/// as a blast zone cannot be refused. NpcTargetWofLifecycle.NoteDeath records the frame exactly as the Wall of Flesh bridge does, so
	/// LocalRespawn's same-step rule sees the same bookkeeping. What happens AFTER the death (the 3 s clock, last standing, where the
	/// fighter comes back) is the lifecycle's (task g8-lifecycle): nothing of it is touched or duplicated here. If g8 publishes a
	/// dedicated "KO this slot as a blast zone would" entry point, replace the body of <see cref="Request"/> and nothing else.
	/// Refusals (no export, the slot not live or not human for the engine, a command already queued this frame) are reported and the
	/// candidate is asked again next sample with its seniority intact.
	/// </summary>
	public static class CameraKoSeam
	{
		/// <summary>MtbWofCommand.death_reason: 11 = "distance" (12 = "world edge"); the engine treats both as the original death.</summary>
		public const uint DeathReason = 11;

		/// <summary>Queues the KO of <paramref name="slot"/> for the engine's next step. True when the engine accepted it; else why not.</summary>
		public static bool Request(EngineSession s, int slot, uint frame, out string refused)
		{
			refused = null;
			if (s?.Mesh == null || slot < 0 || slot >= MeleeCore.MaxSlots) { refused = "no session or slot"; return false; }
			if (!NpcTargetWofNative.Available) { refused = "this melee_core.dll has no mtb_queue_wof (MTB v2.36)"; return false; }
			var command = new NpcTargetWofCommand
			{
				Size = 32,
				Slot = slot,
				Frame = frame,
				Flags = 1,
				Dx = 0f,
				Dy = 0f,
				DeathReason = DeathReason,
				Reserved = 0,
			};
			int rc = NpcTargetWofNative.Queue(in command);
			if (rc < 0)
			{
				NpcTargetWofLifecycle.NoteRejected(slot);
				refused = $"mtb_queue_wof refused ({MeleeCore.Describe(rc)})";
				return false;
			}
			NpcTargetWofLifecycle.NoteDeath(slot, frame);
			return true;
		}
	}
}
