// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:camera-dead-focus (the user, 2026-10-15 23:22: "cuando muere un jugador no pierde el foco del jugador muerto"): the host side of
	/// who the match camera frames. THE CAUSE: the camera frames every fighter through its camera box (CmSubject, melee/cm/camera.c
	/// Camera_8002928C) and Melee drops a dead fighter's box in exactly one place, the Sleep state after the Dead* animation (ftCo_800BFD04);
	/// a KO by the stamina rules (Terrasmash, Stamina, Boss Rush with stamina: ftCo_800C8D00) never reaches Sleep, so the collapsed fighter
	/// stayed a subject of the camera while it lay there (until the host respawned it, or for the rest of the round when it is out). The
	/// decision is <see cref="CameraSubjectPolicy"/>'s (Terraria-free; the synthetic tests drive it): after Melee's own death time the KO'd
	/// fighter is out of the camera. This class reads the fighters after every engine step, runs the policy and tells the engine (MTB v2.50,
	/// mtb_set_camera_subjects). The host's body-keeping (MeleeCameraSystem) follows the mask the engine accepted (<see cref="AppliedMask"/>):
	/// 0 when the export is missing, the last accepted mask when a call fails. The decision (<see cref="OffMask"/>) stays separate. When
	/// nobody is standing the host also keeps the framing it was applying (<see cref="HoldFraming"/>, called with the camera read that
	/// follows <see cref="Refresh"/>): interest, eye/position and fov, until somebody stands. A DLL
	/// without the export keeps Melee's behaviour for the subject set (said once in client.log).
	/// WHAT A ROUND THAT BRINGS PLAYERS BACK MUST CALL: nothing. A new creation (EngineSession.Spawns) starts the policy clean and the DLL
	/// clears its mask; a host respawn of a KO'd fighter (mtb_respawn_percent) ends its KO, so it is a subject again on the next step.
	/// </summary>
	public static class CameraSubjects
	{
		private static readonly CameraSubjectPolicy Policy = new();
		private static readonly CameraSubjectFighter[] Fighters = new CameraSubjectFighter[CameraSubjectPolicy.Fighters];
		private static uint _sent, _said;
		private static int _spawn = int.MinValue;
		private static bool _saidMissing, _saidFailure, _saidThrow;

		/// <summary>Bit s = the policy decided slot s's main fighter is out; bit 4 + s = its second fighter.
		/// The decision, not the mask the engine accepted. The picture follows <see cref="AppliedMask"/>.</summary>
		public static uint OffMask => Policy.OffMask;

		/// <summary>The mask <c>mtb_set_camera_subjects</c> last accepted. 0 when that export is missing; unchanged when a call fails.</summary>
		public static uint AppliedMask => _sent;

		/// <summary>The local fighter (slot 0) is out in the mask the engine accepted: the host stops keeping its body in the picture.</summary>
		public static bool LocalFighterOut => (_sent & CameraSubjectPolicy.MainBit(0)) != 0;

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[camera] " + m);

		/// <summary>A world opens or closes, or the local fighter is released: the policy forgets everything and the DLL's mask (which only a
		/// creation clears by itself) goes back to empty while it can still be reached.</summary>
		internal static void Reset()
		{
			Policy.Reset();
			try
			{
				if (_sent != 0 && MeleeCameraNative.HasSubjects)
					MeleeCameraNative.SetCameraSubjects(0);
			}
			catch (Exception)
			{
				// the engine is gone with its world: nothing left to clear
			}
			_sent = _said = 0;
			_spawn = int.MinValue;
		}

		/// <summary>After every engine step, and once right after a creation (MeleeCameraSystem.BeforeStep): read the fighters, decide, tell the engine.</summary>
		internal static void Refresh(EngineSession s)
		{
			if (s == null)
				return;
			try
			{
				CameraConfig cfg = ModContent.GetInstance<CameraConfig>();
				if (cfg != null && !cfg.UseMeleeCamera)
				{
					// the engine's camera is not what the player sees: nothing to decide (the body-keeping of the host is Terraria's then)
					if (Policy.OffMask != 0 || _sent != 0)
						Reset();
					return;
				}
				if (_spawn != s.Spawns)
				{
					_spawn = s.Spawns;
					_sent = 0;   // the DLL clears its mask at every creation (new fighters, new camera boxes)
				}
				ReadFighters();
				uint mask = Policy.Update(s.Spawns, Fighters);
				// HoldingShot is decided with the mask. The camera read is the next thing the host does, so the interest, eye and fov
				// are held there (HoldFraming), not in this mask send: this block still only tells the engine who is a subject.
				if (!MeleeCameraNative.HasSubjects)
				{
					// Nothing was applied. The host must keep today's behaviour even though the policy may already have decided.
					if ((mask != 0 || _sent != 0) && !_saidMissing)
					{
						_saidMissing = true;
						Log("this melee_core.dll has no mtb_set_camera_subjects (proposed MTB v2.50): a fighter KO'd by the stamina rules stays a camera subject until it respawns");
					}
					_sent = CameraSubjectPolicy.Applied(mask, _sent, false, false);
					return;
				}
				if (mask != _sent)
				{
					int rc = MeleeCameraNative.SetCameraSubjects(mask);
					uint kept = _sent;
					_sent = CameraSubjectPolicy.Applied(mask, _sent, true, rc >= 0);
					if (rc < 0 && !_saidFailure)
					{
						_saidFailure = true;
						Log($"mtb_set_camera_subjects(0x{mask:X}) failed ({MeleeCore.Describe(rc)}): the camera keeps the last accepted mask 0x{kept:X}");
					}
				}
				if (_sent != _said)
				{
					Log(_sent == 0 ? "subjects: every fighter is a camera subject again" : "subjects: out of the camera after Melee's death time (" + Names(_sent) + "); the others frame the shot");
					_said = _sent;
				}
			}
			catch (Exception e)
			{
				if (!_saidThrow)
				{
					_saidThrow = true;
					Log("the camera subjects failed (the engine's own rule stays): " + e.Message);
				}
			}
		}

		/// <summary>After <see cref="Refresh"/>, with the <c>mtb_read_camera</c> result. While nobody is standing, interest, eye/position
		/// and fov on <paramref name="c"/> stay the last shot the host applied. The first step somebody stands applies the read again.
		/// Same policy instance <see cref="Refresh"/> just ran.</summary>
		internal static void HoldFraming(ref MeleeCameraNative.MtbCameraState c) => Policy.HoldFraming(ref c);

		private static void ReadFighters()
		{
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				Fighters[slot] = default;
				Fighters[4 + slot] = default;
				if (MeleeCore.ReadStateSlot(slot, out MtbFighterState st) < 0 || st.Exists == 0
				    || MeleeModesNative.ReadSlotMatch(slot, out MeleeModesNative.MtbSlotMatch m) < 0)
					continue;
				Fighters[slot] = new CameraSubjectFighter { Present = true, Down = m.StaminaDead != 0 };
				if (m.SubExists != 0 && m.SubAsleep == 0)
					Fighters[4 + slot] = new CameraSubjectFighter { Present = true, Down = m.SubStaminaDead != 0 };
			}
		}

		private static string Names(uint mask)
		{
			var sb = new StringBuilder();
			for (int i = 0; i < CameraSubjectPolicy.Fighters; i++)
			{
				if ((mask & (1u << i)) == 0)
					continue;
				if (sb.Length > 0) sb.Append(", ");
				sb.Append('P').Append(i % 4 + 1).Append(i < 4 ? "" : " (second fighter)");
			}
			return sb.ToString();
		}
	}
}
