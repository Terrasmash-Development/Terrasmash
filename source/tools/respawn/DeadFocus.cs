// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;

namespace V249Test;

// camera-dead-focus: what the real engine does with a KO'd / eliminated fighter's camera subject (CmSubject, the cm_804D6460 list), no game.
// Reads the engine's subject list straight from memory with the DLL's map file, and the camera after every step.
//   --dll <melee_core.dll> --files <extracted files> --mode probe              (the installed DLL: what happens today)
//   --dll <v2.50 melee_core.dll> --base <installed melee_core.dll> --mode native   (the v2.50 export + the mod's real CameraSubjectPolicy)
// Evidence level: synthetic test of the real engine (no game).
static partial class Program
{
	internal static int CheckedStep(Native.Api api, Native.Pad[] pads) => api.Step(pads, 4);

	/// <summary>One CmSubject of the engine's list (x64 layout of melee/cm/types.h: next 0, prev 8, state 0x10, flag byte 0x14, pos 0x18, bone_pos 0x24).</summary>
	struct Subj { public int State; public bool Force, WasFramed; public float Px, Py, Bx, By; public IntPtr Ptr; }

	static List<Subj> ReadSubjects(Native.Api api)
	{
		var list = new List<Subj>();
		IntPtr headPtr = Symbol(api.Path, api.Module, "cm_804D6460");
		IntPtr p = Marshal.ReadIntPtr(headPtr);
		int guard = 0;
		while (p != IntPtr.Zero && guard++ < 64)
		{
			byte fl = Marshal.ReadByte(p, 0x14);
			var f = new float[6];
			var raw = new byte[24];
			Marshal.Copy(p + 0x18, raw, 0, 24);
			for (int i = 0; i < 6; i++) f[i] = BitConverter.ToSingle(raw, i * 4);
			list.Add(new Subj { State = Marshal.ReadInt32(p, 0x10), Force = (fl & 2) != 0, WasFramed = (fl & 4) != 0, Px = f[0], Py = f[1], Bx = f[3], By = f[4], Ptr = p });
			p = Marshal.ReadIntPtr(p, 0);
		}
		return list;
	}

	struct DF
	{
		public int F; public int[] Motion; public float[] X, Y; public List<Subj> Subjects; public float Ix, Iy, Fov, Ex, Ey, Ez; public uint Mask, Off;
		public int[] PState, Stam, Stocks;
	}

	enum Rules { Stock, Stamina }
	static uint KoBaseKb = 40;
	static int KoAngle = 45;
	static int Hit2(Session s, int slot, uint applyFrame, float damage, float srcX, uint baseKb, uint growth)
	{
		var h = new Native.IncomingHit { Magic = 0x4842544D, Version = 1, Size = 96, UnitsId = 1, ApplyFrame = applyFrame, VictimSlot = slot, Damage = damage, KbAngle = KoAngle, KbGrowth = growth, BaseKb = baseKb,
			HurtHeight = -1, SrcX = srcX, SrcY = 5f, Flags = 2, SourceKind = 1, SourceIndex = 9, SourceGen = 1, Seq = 1 };
		return s.Api.ApplyHit(ref h);
	}

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SubjectsFn(uint offMask);

	sealed class Opt
	{
		public Rules Rules = Rules.Stamina; public int Stocks = 1; public bool Arena = true; public float[] Xs = { -50f, 50f, 0f }; public int Fighters = 3;
		public int[] KoAt = { -1, -1, -1 }; public int[] RespawnAt = { -1, -1, -1 };
		public int Total = 700;
		/// <summary>Drive the mod's real CameraSubjectPolicy and the export every step (null = never call the export).</summary>
		public CameraSubjectPolicy Policy; public SubjectsFn Export;
		public int Css0 = 8, Css1 = 2, Css2 = 0;
		public int Phantom = -1;   // create a phantom victim at this frame
		public Func<int, Native.Pad> Pad0;
	}

	static List<DF> DeadScene(Session s, Cam cam, Opt o, out string why)
	{
		why = "";
		var rows = new List<DF>();
		var pts = _pts;
		s.BeforeCreate = api =>
		{
			var c = _fd; c.Size = MeleeCameraNative.StageCameraSize;
			int r = cam.Set(ref c); if (r < 0) return r;
			if (o.Fighters >= 3) { r = api.Slot(2, o.Css2, o.Xs[2], 4f, 1f); if (r < 0) return r; }
			var mm = o.Rules == Rules.Stock
				? new Native.Match { Size = 32, MatchKind = 1, Stocks = o.Stocks, TimeLimit = 0, RulesMode = 0, StartHp = 0, EndPolicy = 0 }
				: new Native.Match { Size = 32, MatchKind = 1, Stocks = 1, TimeLimit = 0, RulesMode = 1, StartHp = 150, EndPolicy = 1 };
			r = api.SetMatch(ref mm); if (r < 0) return r;
			return o.Arena ? cam.Points(pts, pts.Length) : 0;
		};
		string w = s.Begin(o.Css0, o.Css1, o.Xs[0], o.Xs[1], 1f, -1f, settle: false);
		s.BeforeCreate = null;
		if (w.Length > 0) { why = "begin: " + w; return rows; }
		if (!o.Arena)
		{
			var fo = new MeleeCameraNative.MtbCameraFollow { Size = MeleeCameraNative.CameraFollowSize, Mode = MeleeCameraNative.FollowOn, Slot = -1, Flags = MeleeCameraNative.FollowNoOffscreen };
			int rcf = cam.Follow(ref fo);
			if (rcf < 0) { why = "follow " + rcf + " " + s.Api.LastError(); return rows; }
		}
		o.Policy?.Reset();
		uint sent = 0;
		string exportWhy = "";
		void Drive()
		{
			if (o.Policy == null) return;
			var fs = new CameraSubjectFighter[CameraSubjectPolicy.Fighters];
			for (int k = 0; k < o.Fighters; k++)
			{
				var st = s.Api.S(k); var m = s.Api.Match(k);
				fs[k] = new CameraSubjectFighter { Present = st.Exists != 0, Down = m.StaminaDead != 0 };
			}
			uint mask = o.Policy.Update(1, fs);
			if (mask != sent && o.Export != null) { int rc = o.Export(mask); if (rc < 0) exportWhy += $" export rc {rc};"; sent = mask; }
		}
		Drive();
		for (int f = 0; f < o.Total; f++)
		{
			for (int k = 0; k < o.Fighters; k++)
			{
				if (f == o.KoAt[k])
				{
					var st = s.Api.S(k);
					int rc = Hit2(s, k, st.Frame, o.Rules == Rules.Stamina ? 150f : 300f, st.PosX - 10f, o.Rules == Rules.Stamina ? KoBaseKb : 400u, o.Rules == Rules.Stamina ? 0u : 100u);
					if (rc != 0) { why = "hit " + rc; return rows; }
				}
				if (f == o.RespawnAt[k])
				{
					int rc = s.Api.Respawn(k, 20f, 40f, 1f);
					if (rc != 0) { why = "respawn " + rc + " " + s.Api.LastError(); return rows; }
				}
			}
			if (f == o.Phantom) { int rc = s.Api.PhantomCreate(s.Abi2.Reserved0 >= 50 ? 64 : Phantom); if (rc != 0) { why = "phantom_create " + rc; return rows; } }
			s.StepN(o.Pad0?.Invoke(f) ?? default, default, default, default);
			Drive();
			var c = new MeleeCameraNative.MtbCameraState { Size = MeleeCameraNative.CameraStateSize };
			cam.Read(ref c);
			var d = new DF { F = f, Motion = new int[3], X = new float[3], Y = new float[3], PState = new int[3], Stam = new int[3], Stocks = new int[3], Subjects = ReadSubjects(s.Api),
				Ix = c.InterestX, Iy = c.InterestY, Fov = c.CobjFov, Ex = c.CobjEyeX, Ey = c.CobjEyeY, Ez = c.CobjEyeZ, Mask = c.OnscreenMask, Off = sent };
			for (int k = 0; k < Math.Min(3, o.Fighters); k++)
			{
				var st = s.Api.S(k); d.Motion[k] = st.ActionState; d.X[k] = st.PosX; d.Y[k] = st.PosY;
				var m = s.Api.Match(k); d.PState[k] = m.PlayerState; d.Stam[k] = m.StaminaDead; d.Stocks[k] = m.StocksLeft;
			}
			rows.Add(d);
		}
		why = exportWhy;
		return rows;
	}

	static string Seg(List<DF> rows, Func<DF, string> key)
	{
		var sb = new StringBuilder();
		string last = null; int start = 0;
		for (int i = 0; i <= rows.Count; i++)
		{
			string k = i < rows.Count ? key(rows[i]) : null;
			if (k != last)
			{
				if (last != null) sb.Append($"[{start}-{rows[i - 1].F}] {last}; ");
				last = k; start = i < rows.Count ? rows[i].F : 0;
			}
		}
		return sb.ToString();
	}

	static byte[] Sig(List<DF> rows)
	{
		using var ms = new MemoryStream();
		foreach (var r in rows)
		{
			foreach (var v in new[] { r.Ix, r.Iy, r.Fov, r.Ex, r.Ey, r.Ez }) ms.Write(BitConverter.GetBytes(v));
			ms.Write(BitConverter.GetBytes(r.Mask));
			for (int k = 0; k < 3; k++) { ms.Write(BitConverter.GetBytes(r.X[k])); ms.Write(BitConverter.GetBytes(r.Y[k])); ms.Write(BitConverter.GetBytes(r.Motion[k])); }
			foreach (var n in r.Subjects) { ms.Write(BitConverter.GetBytes(n.State)); ms.Write(BitConverter.GetBytes(n.Px)); ms.Write(BitConverter.GetBytes(n.Py)); }
		}
		return ms.ToArray();
	}

	static void Run(Session s, string baseDll)
	{
		var argv = Environment.GetCommandLineArgs();
		string mode = "probe";
		for (int i = 0; i + 1 < argv.Length; i++) { if (argv[i] == "--mode") mode = argv[i + 1]; if (argv[i] == "--out") _outDir = argv[i + 1]; }
		if (!StageCameraFile.TryRead(Path.Combine(s.Files, StageCameraFile.FinalDestinationFile), out _fd, out string why)) { Check("FD camera block", false, why); return; }
		_pts = StageFile.ReadPoints(Path.Combine(s.Files, StageFile.FinalDestinationFile), out string pwhy);
		if (_pts == null) { Check("FD stage points", false, pwhy); return; }
		var cam = Cam.Bind(s.Api);
		if (mode == "probe") DeadProbe(s, cam);
		else if (mode == "native") NativeChecks(s, cam, baseDll);
	}

	// ---------------------------------------------------------------- the probe: the installed DLL as it is
	static void DeadProbe(Session s, Cam cam)
	{
		foreach (var (name, rules, stocks, arena, ang, koAt, respawnAt) in new[]
		{
			("stock, 2 stocks, top KO (angle 45): a star KO", Rules.Stock, 2, true, 45, 90, -1),
			("stock, 2 stocks, side KO (angle 0)", Rules.Stock, 2, true, 0, 90, -1),
			("stock, 1 stock (eliminated), top KO", Rules.Stock, 1, true, 45, 90, -1),
			("stock, 1 stock (eliminated), side KO", Rules.Stock, 1, true, 0, 90, -1),
			("stamina (HP 0 by a light hit), arena, no respawn (a round's OUT player)", Rules.Stamina, 1, true, 45, 90, -1),
			("stamina (HP 0), arena, host respawn 180 steps after the KO (Terrasmash)", Rules.Stamina, 1, true, 45, 90, 270),
			("stamina (HP 0), follow mean, no respawn", Rules.Stamina, 1, false, 45, 90, -1),
		})
		{
			KoAngle = ang;
			var o = new Opt { Rules = rules, Stocks = stocks, Arena = arena };
			o.KoAt[2] = koAt; o.RespawnAt[2] = respawnAt;
			var rows = DeadScene(s, cam, o, out string why);
			Say($"\n=== {name}: {(why.Length == 0 ? "ok" : why)}");
			if (rows.Count == 0) continue;
			Say("  victim motion: " + Seg(rows, r => r.Motion[2].ToString()));
			Say("  victim player state / stamina_dead / stocks: " + Seg(rows, r => $"ps{r.PState[2]} sd{r.Stam[2]} st{r.Stocks[2]}"));
			Say("  victim camera box (state 0 Active, 1 Inactive; forced): " + Seg(rows, r => r.Subjects.Count > 2 ? $"state {r.Subjects[2].State} force {r.Subjects[2].Force}" : "none"));
			Say("  engine on-screen mask: " + Seg(rows, r => "0x" + r.Mask.ToString("X")));
		}
		KoAngle = 45;
	}

	// ---------------------------------------------------------------- v2.50
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int HostViewFn(ref NativeHostView.View view);
	static void StationaryRecovery(Session s, Cam cam, SubjectsFn export)
	{
		var host = Marshal.GetDelegateForFunctionPointer<HostViewFn>(NativeLibrary.GetExport(s.Api.Module, "mtb_set_host_view"));
		foreach (int survivor in new[] { 0, 1 })
		{
			var o = new Opt { Arena = false, Fighters = 2, Xs = new[] { -500f, 500f, 0f }, Total = 1 };
			DeadScene(s, cam, o, out string why);
			var view = new NativeHostView.View { Size = 128, Mode = 1, Left = -100, Right = 100, Bottom = -100, Top = 100 };
			for (int k = 0; k < 2; k++) { var st = s.Api.S(k); view.SetBox(k, new NativeHostView.Box { Left = st.PosX - 5, Right = st.PosX + 5, Bottom = st.PosY, Top = st.PosY + 10, PosX = st.PosX, PosY = st.PosY }); }
			host(ref view);
			uint off = (uint)(1 << (1 - survivor));
			export(off);
			for (int f = 0; f < 60; f++) s.StepN(default, default, default, default);
			var c = new MeleeCameraNative.MtbCameraState { Size = MeleeCameraNative.CameraStateSize }; cam.Read(ref c);
			var alive = s.Api.S(survivor);
			var picture = MeleeCameraMath.ViewOf(c, 2);
			Check("survivor enters 16:9 picture after 60 steps", picture.Ok && Math.Abs(picture.CenterX - alive.PosX) < picture.Height * (16.0 / 9) / 2 && Math.Abs(picture.CenterY - alive.PosY) < picture.Height / 2, picture.ToString());
			Check("camera converges to surviving P" + (survivor + 1) + " after 60 steps", Math.Abs(c.InterestX - alive.PosX) < 100, $"interest {c.InterestX} target {c.TargetInterestX} cobj {c.CobjInterestX} survivor {alive.PosX}");
			var target = c;
			target.CobjEyeX += c.TargetPositionX - c.PositionX; target.CobjEyeY += c.TargetPositionY - c.PositionY; target.CobjEyeZ += c.TargetPositionZ - c.PositionZ;
			target.CobjInterestX += c.TargetInterestX - c.InterestX; target.CobjInterestY += c.TargetInterestY - c.InterestY; target.CobjInterestZ += c.TargetInterestZ - c.InterestZ;
			target.CobjFov += c.TargetFov - c.Fov;
			var goal = MeleeCameraMath.ViewOf(target, 2);
			Check("survivor also inside target picture", goal.Ok && Math.Abs(goal.CenterX - alive.PosX) < goal.Height * (16.0 / 9) / 2 && Math.Abs(goal.CenterY - alive.PosY) < goal.Height / 2, goal.ToString());
			// First subject returning after an all-excluded handoff, still stationary.
			DeadScene(s, cam, o, out why); host(ref view); export(0xF); export(off);
			for (int f = 0; f < 60; f++) s.StepN(default, default, default, default);
			cam.Read(ref c); picture = MeleeCameraMath.ViewOf(c, 2); alive = s.Api.S(survivor);
			Check("first returning subject recovers the picture", picture.Ok && Math.Abs(picture.CenterX - alive.PosX) < picture.Height * (16.0 / 9) / 2, picture.ToString());

		}
		string baseline = Path.Combine(Path.GetDirectoryName(s.Api.Path), "../../final/native/melee_core.dll");
		// Explicit environment argument keeps the private fixture reproducible on other workspaces.
		var args = Environment.GetCommandLineArgs();
		for (int a = 0; a + 1 < args.Length; a++) if (args[a] == "--parity-base") baseline = args[a + 1];
		if (File.Exists(baseline))
		{
			var bs = new Session { Api = Native.Load(baseline), Files = s.Files }; bs.Open();
			var bc = Cam.Bind(bs.Api);
			foreach (bool arena in new[] { false, true })
			{
				var o = new Opt { Arena = arena, Total = 180 };
				var current = DeadScene(s, cam, o, out string why);
				var before = DeadScene(bs, bc, o, out string bwhy);
				Check("unused recovery byte parity (arena=" + arena + ")", why.Length == 0 && bwhy.Length == 0 && Sig(current).SequenceEqual(Sig(before)), why + bwhy);
			}
		}
	}

	static void NativeChecks(Session s, Cam cam, string baseDll)
	{
		bool has = NativeLibrary.TryGetExport(s.Api.Module, "mtb_set_camera_subjects", out IntPtr fn);
		Check("v2.50: minor 50 with mtb_set_camera_subjects", s.Abi2.Reserved0 == 50 && has, $"minor {s.Abi2.Reserved0}");
		if (!has) return;
		var export = Marshal.GetDelegateForFunctionPointer<SubjectsFn>(fn);
		StationaryRecovery(s, cam, export);
		Phantom = s.Abi2.Reserved0 >= 50 ? 64 : s.Abi2.Reserved0 >= 49 ? 4 : 3;
		Session bs = null; Cam bcam = null;
		if (baseDll.Length > 0 && File.Exists(baseDll))
		{
			bs = new Session { Api = Native.Load(baseDll), Files = s.Files };
			bs.Open();
			bcam = Cam.Bind(bs.Api);
			Check("the base is the installed v2.49 (minor 49, no mtb_set_camera_subjects)", bs.Abi2.Reserved0 == 49 && !NativeLibrary.TryGetExport(bs.Api.Module, "mtb_set_camera_subjects", out _), $"minor {bs.Abi2.Reserved0}");
			Say($"base {Path.GetFullPath(baseDll)} md5 {Md5(baseDll)}");
		}
		Session norebase = null;
		for (int i = 0; i + 1 < Environment.GetCommandLineArgs().Length; i++)
			if (Environment.GetCommandLineArgs()[i] == "--norebase" && File.Exists(Environment.GetCommandLineArgs()[i + 1]))
			{ norebase = new Session { Api = Native.Load(Environment.GetCommandLineArgs()[i + 1]), Files = s.Files }; norebase.Open(); }
		var def = CameraSubjectRules.Default;
		var hold = def.HoldSteps;

		// ---- A. parity when the export is never called (the camera, every fighter, every subject box: byte for byte)
		if (bs != null)
		{
			foreach (var (name, rules, stocks, arena, ang) in new[]
			{
				("stamina KO, arena", Rules.Stamina, 1, true, 45), ("stamina KO, follow mean", Rules.Stamina, 1, false, 45),
				("stock KO eliminated, side, arena", Rules.Stock, 1, true, 0), ("stock KO with stocks left, top, arena", Rules.Stock, 2, true, 45),
			})
			{
				KoAngle = ang;
				var o = new Opt { Rules = rules, Stocks = stocks, Arena = arena }; o.KoAt[2] = 90; o.RespawnAt[2] = rules == Rules.Stamina ? 270 : -1;
				var a = DeadScene(s, cam, o, out string wa);
				var b = DeadScene(bs, bcam, o, out string wb);
				Check($"A parity, the export never called ({name}): v2.50 == v2.49, camera + fighters + subject boxes, {a.Count} steps", wa.Length == 0 && wb.Length == 0 && Sig(a).SequenceEqual(Sig(b)), wa + wb);
			}
			KoAngle = 45;
		}

		// ---- B. the rule with the mod's real policy, arena: the victim far from the two living ones
		// positions: victim (slot 2, Falcon) at -100, Mario at 60, Fox at 100 on the 240-unit floor
		float[] xs = { 60f, 100f, -100f };
		Opt Base(bool policy, bool arena = true) => new Opt { Arena = arena, Xs = xs, Policy = policy ? new CameraSubjectPolicy() : null, Export = policy ? export : null, KoAt = new[] { -1, -1, 90 }, Total = 520 };
		var oldRows = DeadScene(s, cam, new Opt { Arena = true, Xs = xs, KoAt = new[] { -1, -1, 90 }, Total = 520 }, out string w0);       // no export call: the camera as it is today
		var newRows = DeadScene(s, cam, Base(true), out string w1);
		// reference: the two living fighters alone (the third was never there)
		var refRows = DeadScene(s, cam, new Opt { Arena = true, Xs = xs, Fighters = 2, Total = 520 }, out string w2);
		Check("B scenes ran", w0.Length == 0 && w1.Length == 0 && w2.Length == 0, w0 + w1 + w2);
		if (newRows.Count == 0 || oldRows.Count == 0 || refRows.Count == 0) return;
		Say("  victim camera box with the policy: " + Seg(newRows, r => $"force {r.Subjects[2].Force} (mask 0x{r.Off:X})"));
		int ko = newRows.FindIndex(r => r.Stam[2] != 0);
		Check("B the victim is KO'd by the stamina rules at the step 90 and stays down (stamina_dead, motion lying)", ko == 90 && newRows[^1].Stam[2] != 0, $"first stamina_dead step {ko}");
		Check($"B the victim is a camera subject for exactly Melee's death time: not forced from the KO through KO+{hold - 1}", Enumerable.Range(ko, hold).All(i => !newRows[i].Subjects[2].Force), "");
		Check($"B ... and forced out of the camera from KO+{hold} on, until the end", Enumerable.Range(ko + hold, newRows.Count - ko - hold).All(i => newRows[i].Subjects[2].Force), "first not forced: " + Enumerable.Range(ko + hold, newRows.Count - ko - hold).Cast<int?>().FirstOrDefault(i => !newRows[i.Value].Subjects[2].Force));
		Check("B the living fighters' boxes are never forced", newRows.All(r => !r.Subjects[0].Force && !r.Subjects[1].Force), "");
		Check("B the engine's own state of the victim's box is never touched (still Active: Melee's rule is not replaced)", newRows.All(r => r.Subjects[2].State == 0), "");
		int at = ko + hold + 240;
		float dI = Math.Abs(newRows[at].Ix - refRows[at].Ix) + Math.Abs(newRows[at].Iy - refRows[at].Iy);
		float dFov = Math.Abs(newRows[at].Fov - refRows[at].Fov), dEz = Math.Abs(newRows[at].Ez - refRows[at].Ez);
		float oI = Math.Abs(oldRows[at].Ix - refRows[at].Ix) + Math.Abs(oldRows[at].Iy - refRows[at].Iy), oEz = Math.Abs(oldRows[at].Ez - refRows[at].Ez);
		Say($"  240 steps after the hold: camera interest ({newRows[at].Ix:F2}, {newRows[at].Iy:F2}) eye z {newRows[at].Ez:F2} with the policy; ({oldRows[at].Ix:F2}, {oldRows[at].Iy:F2}) eye z {oldRows[at].Ez:F2} today; ({refRows[at].Ix:F2}, {refRows[at].Iy:F2}) eye z {refRows[at].Ez:F2} for the two living alone");
		Check("B the living frame the shot alone: with the victim out the camera equals the two-fighter camera (interest, eye, fov within 0.05)", dI < 0.05 && dEz < 0.05 && dFov < 0.05, $"d interest {dI:F4} d eye z {dEz:F4} d fov {dFov:F4}");
		Check("B (the negative control) today's camera is NOT the two-fighter camera: the body keeps pulling it", oI > 1f || oEz > 1f, $"d interest {oI:F3} d eye z {oEz:F3}");
		Check("B the mask is one bit: slot 2 main (0x4)", newRows[^1].Off == 0x4u, $"0x{newRows[^1].Off:X}");

		// ---- C. the host's respawn brings him back (Terrasmash): subject again on the next step, the shot goes back to three
		{
			var o = Base(true); o.RespawnAt[2] = ko + 180; o.Total = 640;
			var rows = DeadScene(s, cam, o, out string wc);
			var ro = new Opt { Arena = true, Xs = xs, Total = 640, KoAt = new[] { -1, -1, 90 }, RespawnAt = new[] { -1, -1, ko + 180 } };
			var plain = DeadScene(s, cam, ro, out string wp);   // today
			int rs = rows.FindIndex(r => r.F > ko + 180 && r.Stam[2] == 0);
			Check("C the respawn ends the KO (stamina_dead 0) and the box is no longer forced on that same step", wc.Length == 0 && rs > 0 && !rows[rs].Subjects[2].Force && rows[rs].Off == 0, $"{wc} step {rs}");
			Check("C ... and the box stayed forced right until the step before the respawn call", rows[ko + 179].Subjects[2].Force && rows[ko + 179].Stam[2] != 0, "");
			Check("C ... and the same respawn without the policy gives the same fighters (the host's respawn is untouched)", wp.Length == 0 && rows.Select(r => r.X[2]).SequenceEqual(plain.Select(r => r.X[2])) && rows.Select(r => r.Motion[2]).SequenceEqual(plain.Select(r => r.Motion[2])), wp);
		}

		// ---- D. everybody KO'd: nobody is taken out (the last shot stays), then one comes back and the rest go out at once
		{
			var o = Base(true); o.KoAt = new[] { 90, 90, 90 }; o.RespawnAt = new[] { 400, -1, -1 }; o.Total = 560;
			var rows = DeadScene(s, cam, o, out string wd);
			bool none = rows.Where(r => r.F < 400).All(r => r.Off == 0 && r.Subjects.All(n => !n.Force));
			Check("D three KO'd, nobody standing: the policy takes nobody out (no empty camera)", wd.Length == 0 && none, wd);
			var after = rows.Where(r => r.F > 400 + 3).ToList();
			Check("D slot 0 respawns: the two bodies are out at once, slot 0 is a subject (mask 0x6)", after.Count > 0 && after.All(r => r.Off == 0x6u && !r.Subjects[0].Force && r.Subjects[1].Force && r.Subjects[2].Force), after.Count > 0 ? $"0x{after[0].Off:X}" : "no rows");
			Check("D the camera never became unusable (finite interest, positive fov) in the whole scene", rows.All(r => float.IsFinite(r.Ix) && float.IsFinite(r.Iy) && r.Fov > 0), "");
		}

		// ---- E. a round that brings the KO'd back as they were (the carried KO of a re-creation): out from the first step, no second hold
		{
			var pol = new CameraSubjectPolicy();
			var fs = new CameraSubjectFighter[8];
			fs[0] = new CameraSubjectFighter { Present = true, Down = false };
			fs[1] = new CameraSubjectFighter { Present = true, Down = false };
			fs[2] = new CameraSubjectFighter { Present = true, Down = true };
			Check("E (policy) a creation whose first read has slot 2 KO'd: it is out at once, nobody else", pol.Update(7, fs) == 0x4u, "");
			Check("E ... and the next creation starts clean (everybody up: nobody out)", pol.Update(8, new CameraSubjectFighter[] { new() { Present = true }, new() { Present = true }, new() { Present = true } }) == 0, "");
		}

		// ---- F. the follow mean (exploring): the stage centre is re-based when a body leaves the mean, so the camera ends as the camera of the living alone
		{
			Native.Pad Walk(int f) => new Native.Pad { StickX = 0.5f };
			Opt Fo(bool policy, int fighters = 3) => new Opt { Arena = false, Xs = xs, Fighters = fighters, Policy = policy ? new CameraSubjectPolicy() : null, Export = policy ? export : null, KoAt = new[] { -1, -1, 90 }, Total = 520, Pad0 = Walk };
			var fol = DeadScene(s, cam, Fo(true), out string wf);
			var tod = DeadScene(s, cam, Fo(false), out string wf2);
			var rf = DeadScene(s, cam, Fo(false, 2), out string wf3);
			Check("F follow-mean scenes ran (Mario walks right all the while; the victim far to the left falls at step 90)", wf.Length == 0 && wf2.Length == 0 && wf3.Length == 0, wf + wf2 + wf3);
			if (fol.Count > 0 && tod.Count > 0 && rf.Count > 0)
			{
				int k = fol.FindIndex(r => r.Off != 0);
				int a2 = k + 300;
				float Gap(List<DF> x, List<DF> y, int i) => Math.Abs((x[i].Ex - x[i].Ix) - (y[i].Ex - y[i].Ix)) + Math.Abs(x[i].Ix - y[i].Ix) + Math.Abs(x[i].Ez - y[i].Ez) * 0.1f;
				Say($"  follow mean (Mario walking): 300 steps after the mask: interest ({fol[a2].Ix:F2}, {fol[a2].Iy:F2}) eye-interest x {fol[a2].Ex - fol[a2].Ix:F3} eye z {fol[a2].Ez:F2} with the policy; ({tod[a2].Ix:F2}, {tod[a2].Iy:F2}) {tod[a2].Ex - tod[a2].Ix:F3} {tod[a2].Ez:F2} today; ({rf[a2].Ix:F2}, {rf[a2].Iy:F2}) {rf[a2].Ex - rf[a2].Ix:F3} {rf[a2].Ez:F2} for the two living alone");
				float dp = Gap(fol, rf, a2), dt = Gap(tod, rf, a2);
				Check("F with the policy the camera is the camera of the two living alone (gap < 2); today it is not (gap > 10)", dp < 2f && dt > 10f, $"policy {dp:F3} today {dt:F3}");
				if (norebase != null)
				{
					var ncam = Cam.Bind(norebase.Api);
					var nr = DeadScene(norebase, ncam, new Opt { Arena = false, Xs = xs, Policy = new CameraSubjectPolicy(), Export = Marshal.GetDelegateForFunctionPointer<SubjectsFn>(NativeLibrary.GetExport(norebase.Api.Module, "mtb_set_camera_subjects")), KoAt = new[] { -1, -1, 90 }, Total = 520, Pad0 = Walk }, out string wn);
					float dn = nr.Count > a2 ? Gap(nr, rf, a2) : -1f;
					Say($"  control without the re-basing of the followed point: gap to the living alone {dn:F3} (the stage centre jumps by the corpse's share of the mean)");
					Check("F (the control) the same DLL WITHOUT the re-basing ends farther from the living alone's camera than the real one", wn.Length == 0 && dn > dp + 3f, $"control {dn:F3} real {dp:F3}");
				}
			}
		}

		// ---- G. refusals, the creation clears the mask, the phantom is never touched, the second fighter has its own bit
		{
			var o = Base(false); o.Total = 5;
			DeadScene(s, cam, o, out _);
			Check("G a bit above 7 -> MTB_E_ARG; a valid mask -> MTB_OK", export(0x100) == MeleeCore.E_ARG && export(0x4) == 0, "");
			var n1 = ReadSubjects(s.Api);
			Check("G mask 0x4 forces slot 2's box and nobody else's", n1.Count == 3 && !n1[0].Force && !n1[1].Force && n1[2].Force, string.Join(",", n1.Select(x => x.Force)));
			Check("G mask 0 clears it", export(0) == 0 && ReadSubjects(s.Api).All(x => !x.Force), "");
			export(0x4);
			DeadScene(s, cam, new Opt { Total = 3 }, out _);   // a new case: reset + creation
			Check("G a new creation clears the mask (new fighters, new boxes)", ReadSubjects(s.Api).All(x => !x.Force), "");
			s.Api.Reset();
			Check("G after mtb_reset (no fighters) -> MTB_E_STATE", export(0x4) == MeleeCore.E_STATE, "");
			// the phantom victim: parked out of the camera by v2.48; the mask never clears that
			var op = new Opt { Total = 60, Phantom = 10 };
			var rows = DeadScene(s, cam, op, out string wph);
			var nodes = ReadSubjects(s.Api);
			export(0x0); var nodes0 = ReadSubjects(s.Api);
			export(0xF); var nodesF = ReadSubjects(s.Api);
			Check("G phantom: its box (the 4th) stays forced inactive whatever the mask (0 or 0xF); the real three follow the mask", wph.Length == 0 && nodes.Count == 4 && nodes0[3].Force && nodesF[3].Force && nodes0.Take(3).All(x => !x.Force) && nodesF.Take(3).All(x => x.Force), $"{wph} {nodes.Count} nodes");
			// Ice Climbers: Nana's own bit (bit 4 + slot)
			var oi = new Opt { Total = 30, Css0 = 14, Fighters = 2 };
			DeadScene(s, cam, oi, out string wi);
			var ic = ReadSubjects(s.Api);
			export(0x10); var icN = ReadSubjects(s.Api);
			Say($"  Ice Climbers: {ic.Count} camera boxes; with bit 4 forced: {string.Join(",", icN.Select(x => x.Force ? "F" : "-"))} ({wi})");
			Check("G the second fighter has its own bit: bit 4 forces one box of the slot-0 pair and not the main fighter's", ic.Count >= 3 && icN.Count(x => x.Force) == 1, $"{icN.Count(x => x.Force)} forced of {icN.Count}");
		}

		// ---- H. determinism: the same inputs twice give the same engine
		{
			var a = DeadScene(s, cam, Base(true), out string wa);
			var b = DeadScene(s, cam, Base(true), out string wb);
			Check("H the same scene twice (policy + export) is byte-identical", wa.Length == 0 && wb.Length == 0 && Sig(a).SequenceEqual(Sig(b)), wa + wb);
		}
		// ---- J. the savestate: the mask is rollback data (a snapshot taken with the mask set, restored, replays the same steps)
		{
			var o = new Opt { Arena = true, Xs = xs, KoAt = new[] { -1, -1, -1 }, Total = 0 };
			DeadScene(s, cam, o, out string wj);
			for (int i = 0; i < 30; i++) s.StepN(default, default, default, default);
			Check("J mask 0x4 set on a running scene", export(0x4) == 0, wj);
			var restore = Snapshot(s.Api);
			List<byte[]> Run40()
			{
				var list = new List<byte[]>();
				for (int i = 0; i < 40; i++)
				{
					s.StepN(new Native.Pad { StickX = 0.4f }, default, default, default);
					var c = new MeleeCameraNative.MtbCameraState { Size = MeleeCameraNative.CameraStateSize };
					cam.Read(ref c);
					var sub = ReadSubjects(s.Api);
					using var ms = new MemoryStream();
					foreach (var v in new[] { c.InterestX, c.InterestY, c.CobjFov, c.CobjEyeX, c.CobjEyeY, c.CobjEyeZ }) ms.Write(BitConverter.GetBytes(v));
					foreach (var n in sub) { ms.WriteByte(n.Force ? (byte)1 : (byte)0); ms.Write(BitConverter.GetBytes(n.State)); ms.Write(BitConverter.GetBytes(n.Px)); }
					list.Add(ms.ToArray());
				}
				return list;
			}
			var first = Run40();
			export(0x0);    // a change after the snapshot: restoring must bring the mask (and the boxes) back
			s.StepN(default, default, default, default);
			restore();
			var second = Run40();
			Check("J restoring the snapshot restores the mask: the 40 steps replay byte for byte, the box forced again", first.Count == 40 && second.Count == 40 && first.Zip(second).All(p => p.First.SequenceEqual(p.Second)) && ReadSubjects(s.Api)[2].Force, "");
		}
		// ---- I. the stock rules need nothing: the policy asks for nobody and the camera equals v2.49's
		if (bs != null)
		{
			KoAngle = 0;
			var o = new Opt { Rules = Rules.Stock, Stocks = 1, Xs = xs, KoAt = new[] { -1, -1, 90 }, Policy = new CameraSubjectPolicy(), Export = export, Total = 520 };
			var a = DeadScene(s, cam, o, out string wa);
			var b = DeadScene(bs, bcam, new Opt { Rules = Rules.Stock, Stocks = 1, Xs = xs, KoAt = new[] { -1, -1, 90 }, Total = 520 }, out string wb);
			KoAngle = 45;
			Check("I stock rules, eliminated: the policy never asks for anybody (mask 0) and v2.50 + policy == v2.49, byte for byte", wa.Length == 0 && wb.Length == 0 && a.All(r => r.Off == 0) && Sig(a).SequenceEqual(Sig(b)), wa + wb);
		}
	}
}
