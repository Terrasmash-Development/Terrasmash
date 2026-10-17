// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;

// Task ans-grab, rows 61 and 62, on the real engine (synthetic test, no game). Not part of the mod (tools/** is removed from its
// build): run_answers_native.py copies it next to a private copy of native-patch/harness/GrabSeamTest and calls AnswerChecks after
// the harness's own checks. The host's decisions come from the mod's real NpcGrabPolicy (linked), the engine's answers from the DLL.
namespace GrabSeamTest;

static partial class Program
{
	/// <summary>
	/// What the host does after the release (NpcGrab.Follow, row 62), replayed on the engine: from the step the phantom is let go, if
	/// the grabber's throw shoots (NpcGrabPolicy.ThrowShotKind), the enemy stays on the phantom while KeepFollowingThrow says so.
	/// Returns the frames followed (-1 = this throw does not shoot), the distinct shots seen, the hits the shots landed on the phantom
	/// (its percent rising after the release) and whether a shot was still alive when the follow ended.
	/// </summary>
	static (int followed, int shots, int hits, bool shotLeft, int motion, string why) ThrowAndFollow(Session s, int css, float sx, float sy)
		=> ThrowAndFollow(s, css, sx, sy, out _, out _);

	/// <summary>The same, also counting what happened BEFORE the release, while the phantom was still held in the throw: the grabber's
	/// items that appeared (any kind) and the hits the phantom took (those the host already mirrors in its held branch).</summary>
	static (int followed, int shots, int hits, bool shotLeft, int motion, string why) ThrowAndFollow(Session s, int css, float sx, float sy,
		out int heldShots, out int heldHits)
	{
		heldShots = heldHits = 0;
		string why = GrabCase(s, css, ZPad, out _, out _, NpcGrabPolicy.GrabPercent(NpcGrabPolicy.CatchKindStandard, Percent));
		if (why.Length > 0) return (-2, 0, 0, false, -1, why);
		if (StepUntil(s, () => s.Api.G(0).MotionId == CatchWait, 40) < 0) return (-2, 0, 0, false, -1, "no CatchWait");
		s.Step(default, default);
		s.Step(new Native.Pad { StickX = sx, StickY = sy }, default);
		int kind = s.Api.S(0).FighterKind, throwMotion = -1, shotKind = -1, followed = 0, hits = 0;
		uint start = 0; float last = s.Api.G(3).Percent; bool alive = false;
		var seen = new HashSet<uint>(); var seenHeld = new HashSet<uint>();
		for (int f = 0; f < 600; f++)
		{
			s.Step(default, default);
			var g = s.Api.G(0); var ph = s.Api.G(3);
			uint frame = s.Api.S(0).Frame;
			if (throwMotion < 0)
			{
				if (ph.Held != 0)
				{
					int nh = s.Api.ReadItems(out var held);
					for (int i = 0; i < nh && i < held.Length; i++) if (held[i].OwnerSlot == 0) seenHeld.Add(held[i].Uid);
					if (ph.Percent > last + 0.01f) heldHits++;
					last = ph.Percent;
					heldShots = seenHeld.Count;
					continue;
				}
				shotKind = NpcGrabPolicy.ThrowShotKind(kind, g.MotionId);
				if (shotKind < 0) return (-1, 0, 0, false, g.MotionId, "");
				throwMotion = g.MotionId; start = frame; last = ph.Percent;   // the throw's own damage is the release's, not a shot's
			}
			int n = s.Api.ReadItems(out var items);
			alive = false;
			for (int i = 0; i < n && i < items.Length; i++)
				if (items[i].OwnerSlot == 0 && items[i].Kind == shotKind) { alive = true; seen.Add(items[i].Uid); }
			if (ph.Percent > last + 0.01f) hits++;
			last = ph.Percent;
			if (!NpcGrabPolicy.KeepFollowingThrow(throwMotion, g.MotionId, alive, unchecked(frame - start))) break;
			followed++;
		}
		return (followed, seen.Count, hits, alive, throwMotion, "");
	}

	/// <summary>Mario grabs the phantom asked at <paramref name="percent"/>; nobody touches anything until it is let go.</summary>
	static int HoldAlone(Session s, float percent, out float timer, out int frames, out string why)
	{
		why = GrabCase(s, 8, ZPad, out _, out _, percent);
		timer = s.Api.G(3).GrabTimer;
		frames = StepUntil(s, () => s.Api.G(3).Held == 0, 400);
		int motion = s.Api.G(3).MotionId;
		s.Api.PhantomPark(3, 1);
		return motion;
	}

	static void AnswerChecks(Session s)
	{
		// ---- row 61: the standard grab asks 0 %: Melee's own escape timer at 0 % (fn_800DA8E4 with PlCo.dat: 75 frames), vs 50 %
		{
			float asked = NpcGrabPolicy.GrabPercent(NpcGrabPolicy.CatchKindStandard, Percent);
			int out0 = HoldAlone(s, asked, out float t0, out int f0, out string w0);
			int out50 = HoldAlone(s, Percent, out float t50, out int f50, out string w50);
			Check("row 61: the host asks 0 % for Mario's standard grab whatever NpcReferencePercent is (50 here)", asked == 0f && w0.Length == 0, w0);
			Check("row 61: Melee's timer at 0 % = 75 frames (0 x 1.6 + 8 x (9 - 9) + 30 + 15 x (4 - 1), PlCo.dat); at 50 % 80 more (50 x 1.6)",
				Math.Abs(t0 - 75f) <= 1f && Math.Abs((t50 - t0) - 80f) <= 0.01f && w50.Length == 0, $"timer {t0:0.##} at 0 %, {t50:0.##} at 50 %");
			Check("row 61: untouched, the enemy is let go (CaptureCut 229) about 75 frames (1.25 s) after the catch, against about 155 (2.6 s) at 50 %",
				f0 >= 70 && f0 <= 80 && f50 >= 150 && f50 <= 160 && out0 == CaptureCut && out50 == CaptureCut, $"{f0} frames at 0 %, {f50} at 50 %; phantom {out0} / {out50}");
			Say($"row 61: hold {f0} frames = {f0 / 60f:0.##} s at 0 % (was {f50} frames = {f50 / 60f:0.##} s at the old 50 %)");
		}

		// ---- row 62: the throws that shoot keep the enemy on the phantom until the shots are over; the others do not
		{
			var r = ThrowAndFollow(s, 10, 1f, 0f);
			Check("row 62: Mewtwo's forward throw: the enemy stays on the flying phantom, its 5 shadow balls (item 112) hit it, and the follow ends with no ball left",
				r.why.Length == 0 && r.motion == ThrowF && r.followed > 0 && r.followed < (int)NpcGrabPolicy.FollowThrowMaxFrames && r.shots == 5 && r.hits >= 2 && !r.shotLeft,
				$"{r.why} followed {r.followed} frames, balls {r.shots}, hits on the phantom {r.hits}, ball left {r.shotLeft}");
			s.Api.PhantomPark(3, 1);
			var b = ThrowAndFollow(s, 10, -1f, 0f);
			Check("row 62: Mewtwo's back throw shoots nothing: no follow, the normal launch (ThrowB 220)", b.followed == -1 && b.motion == ThrowB, $"{b.why} followed {b.followed} motion {b.motion}");
			s.Api.PhantomPark(3, 1);
			{
				var d = ThrowAndFollow(s, 2, 0f, -1f, out int heldShots, out int heldHits);
				Check("row 62: Fox's down throw (222): its lasers hit the victim while it is still held (the held branch mirrors them), so no follow after the release",
					d.followed == -1 && d.motion == ThrowLw && heldShots >= 1 && heldHits >= 1, $"{d.why} followed {d.followed} motion {d.motion}; while held {heldShots} item(s), {heldHits} hit(s)");
				s.Api.PhantomPark(3, 1);
			}
			foreach (var (css, name, sx, sy, motion, shot) in new[]
			{
				(2, "Fox", 0f, 1f, ThrowHi, NpcGrabPolicy.ItemFoxLaser), (2, "Fox", -1f, 0f, ThrowB, NpcGrabPolicy.ItemFoxLaser),
				(20, "Falco", 0f, 1f, ThrowHi, NpcGrabPolicy.ItemFalcoLaser), (20, "Falco", -1f, 0f, ThrowB, NpcGrabPolicy.ItemFalcoLaser),
			})
			{
				var t = ThrowAndFollow(s, css, sx, sy, out int heldShots, out int heldHits);
				Say($"row 62: {name} throw {motion}: while still held {heldShots} item(s) appeared and the phantom took {heldHits} hit(s); after the release: followed {t.followed}, shots {t.shots}, hits {t.hits}");
				// a point-blank shot can hit on the step it is born and never be listed (Falco's back throw): the throw's own motion covers it
				Check($"row 62 (generalized): {name}'s {(motion == ThrowHi ? "up" : "back")} throw ({motion}) shoots lasers (item {shot}) after the release: the enemy stays on the phantom until the throw and its shots are over, and they hit it",
					t.why.Length == 0 && t.motion == motion && t.followed > 0 && t.followed < (int)NpcGrabPolicy.FollowThrowMaxFrames && t.hits >= 1 && !t.shotLeft
					&& (motion == ThrowB || t.shots >= 1),
					$"{t.why} motion {t.motion} followed {t.followed} frames, lasers {t.shots}, hits on the phantom {t.hits}, laser left {t.shotLeft}");
				s.Api.PhantomPark(3, 1);
			}
			var m = ThrowAndFollow(s, 8, 1f, 0f);
			Check("row 62: Mario's forward throw shoots nothing: no follow (the launch stays the ThrowData one)", m.followed == -1 && m.motion == ThrowF, $"{m.why} followed {m.followed} motion {m.motion}");
			s.Api.PhantomPark(3, 1);
		}
	}
}
