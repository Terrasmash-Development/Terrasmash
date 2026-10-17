// SPDX-License-Identifier: GPL-3.0-or-later
// kirby-dk-copy (u09c): Kirby swallowing a Melee fighter must keep a valid 3D view, whoever he swallows.
// The real Common/Rendering/KirbyCopyModels.cs (Terraria-free) against Kirby's pose snapshots:
//   * FighterRenderer.RenderFighter gives up with "no visible mesh" when the visible base meshes of Kirby have no bounds. While one
//     of the five PARTS copies (Donkey Kong, Jigglypuff, Mewtwo, Falco, Mr. Game & Watch) lasts, Melee hides every base mesh and the
//     copy's own PlKb<costume>Cp?? model is Kirby's body, so the old rule (the base meshes alone) gave up on all five: the swallow
//     of Donkey Kong ended in the Terraria player for as long as the copy lasted (client.log 2026-10-15 22:52:18).
//   * Evidence levels: "synthetic" = poses built from the shapes of converted model files (a fabricated set written to a temp
//     folder, and the real converted folder when readable); "real snapshot" = poses read from the installed melee_core.dll
//     (tools/damage/fixtures, and the `engine` mode below); never "works in game".
//   * g23: a metal frame of Kirby, Mario and Mr. Game & Watch still has a body box (no "no visible mesh", so no Terraria
//     player). Mr. Game & Watch's copy has no _metal file: the hidden parts meshes are drawn and flagged MetalLook.
//     A model that throws on one slot backs off that slot only; the other slots still draw; the warn key is logged once.
//   dotnet run -- [engine <melee_core.dll> <extracted files dir>]
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Rendering;
using static MeleeTerraria.Common.Engine.MeleeModesNative;
using BodyDraw = MeleeTerraria.Common.Rendering.KirbyCopyModels.BodyDraw;
using KC = MeleeTerraria.Common.Rendering.KirbyCopyModels;

static class KbCopyTests
{
	static string RealModels => Environment.GetEnvironmentVariable("MELEE_MODELS") ?? "";
	static int passed, failed;

	static void Check(string what, bool ok, string detail = "")
	{
		if (ok) { passed++; return; }
		failed++;
		Console.WriteLine("  FAIL " + what + (detail.Length > 0 ? ": " + detail : ""));
	}

	// FighterKind (ft/forward.h) -> name; Nana (11) is copied as Popo and is no fighter of the select screen.
	static readonly string[] KindName =
	{
		"Mario", "Fox", "Captain Falcon", "Donkey Kong", "Kirby", "Bowser", "Link", "Sheik", "Ness", "Peach", "Popo", "Nana", "Pikachu",
		"Samus", "Yoshi", "Jigglypuff", "Mewtwo", "Luigi", "Marth", "Zelda", "Young Link", "Dr. Mario", "Falco", "Pichu", "Mr. Game & Watch", "Ganondorf", "Roy",
	};
	static readonly int[] PartsKinds = { 3, 15, 16, 22, 24 };
	static bool IsParts(int kind) => Array.IndexOf(PartsKinds, kind) >= 0;
	static IEnumerable<int> Kinds() { for (int k = 0; k < KindName.Length; k++) if (k != 11) yield return k; }   // the 26 fighters

	static int Main(string[] a)
	{
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
		bool engine = a.Length >= 3 && a[0] == "engine";
		if (engine) EngineSuite(a[1], a[2]);
		else Suite();
		Console.WriteLine($"KBCOPY TEST {(engine ? "engine" : "synthetic")}: {passed} checks passed, {failed} failed");
		return failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- pose and model builders

	static void W(byte[] b, int o, int v) => BitConverter.TryWriteBytes(new Span<byte>(b, o, 4), v);
	static void Wf(byte[] b, int o, float v) => BitConverter.TryWriteBytes(new Span<byte>(b, o, 4), v);

	/// <summary>A minimal MTBM v1 file (tools/model_convert layout): one triangle per mesh, weighted to its joint, identity bind.</summary>
	static void WriteMtbm(string path, int source, int[] parent, int[] meshJoint)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		using var w = new BinaryWriter(File.Create(path));
		w.Write(MtbmModel.Magic); w.Write(1u); w.Write(84u); w.Write(parent.Length); w.Write(meshJoint.Length); w.Write(0); w.Write(source); w.Write(0u);
		foreach (int p in parent)
		{
			w.Write(p); w.Write(0u); w.Write(0u); w.Write(0u);
			for (int k = 0; k < 24; k++) w.Write(k % 12 == 0 || k % 12 == 5 || k % 12 == 10 ? 1f : 0f);   // bind, then the inverse bind: identity
		}
		foreach (int joint in meshJoint)
		{
			w.Write(joint); w.Write(0u); w.Write(0); w.Write(0); w.Write(0);
			for (int k = 0; k < 12; k++) w.Write(0f);
			w.Write(4u); w.Write(new byte[12]); w.Write(1f); w.Write(0f); w.Write(0u); w.Write(new byte[12]); w.Write(0);
			for (int q = 0; q < 4; q++)
			{
				w.Write(0); w.Write(0u); w.Write(0); w.Write(0); w.Write(0); w.Write((byte)1); w.Write((byte)1); w.Write((ushort)0);
				for (int k = 0; k < 6; k++) w.Write(0f);
				w.Write(0u);
			}
			w.Write(3); w.Write(3);
			for (int v = 0; v < 3; v++)
			{
				w.Write(v == 1 ? 1f : 0f); w.Write(v == 2 ? 1f : 0f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
				for (int k = 0; k < 4; k++) w.Write(0f);
				w.Write(new byte[] { 255, 255, 255, 255 });
				w.Write(new byte[] { (byte)joint, 0, 0, 0, 0, 0, 0, 0 });
				for (int k = 0; k < 8; k++) w.Write(k == 0 ? 1f : 0f);
			}
			w.Write(0u); w.Write(1u); w.Write(2u);
		}
	}

	static int[] FirstMesh(MtbmModel m)
	{
		var f = new int[m.JointCount + 1];
		foreach (MtbmMesh me in m.Meshes) f[me.Joint + 1]++;
		for (int j = 0; j < m.JointCount; j++) f[j + 1] += f[j];
		return f;
	}

	/// <summary>
	/// A fighter snapshot in the DLL's layout (80 B header, 64 B joints, 16 B DObjs; MeleeCore.Pose*): Kirby's live joints with identity
	/// matrices, then the DObjs entry by entry as ftKb_SpecialN_800EF0E4 leaves them. parts == null: plain Kirby or a hat copy
	/// (every few base meshes visible). Otherwise the five parts copies' rule, taken from the real snapshots: every base DObj hidden
	/// (flags 1), then the copy's meshes (half of them visible, flags 4) and the metal file's (hidden, not METAL) appended to the entry;
	/// joints past the body's are INSERTED. baseMetal: the body's own METAL DObjs (Stone), on entry 0 after its meshes.
	/// hideParts: every copy mesh is flag 1 (a metal parts-copy whose group 0 Melee hid). hideGroup0: every base mesh is
	/// flag 1 and the metal DObjs are flag 0x14 (VISIBLE|METAL) with model_index -1, and draw_flags carries PoseMetal.
	/// </summary>
	static byte[] BuildPose(MtbmModel body, int baseMetal, KC.Shape parts, KC.Shape metal, bool metalDraw = false, bool hideParts = false, bool hideGroup0 = false)
	{
		int nj = parts?.Joints ?? body.JointCount;
		int[] first = FirstMesh(body);
		var dob = new List<(int e, int mi, uint fl)>();
		int nmd = 0;
		for (int e = 0; e < nj; e++)
		{
			bool inserted = e >= body.JointCount;
			if (!inserted)
			{
				for (int m = first[e]; m < first[e + 1]; m++) dob.Add((e, nmd++, parts != null || hideGroup0 ? 1u : (m % 4 == 0 ? 4u : 1u)));
				if (e == 0) for (int k = 0; k < baseMetal; k++) dob.Add((0, -1, hideGroup0 ? 0x14u : 0x11u));
			}
			if (parts == null) continue;
			int np = parts.First[e + 1] - parts.First[e];
			for (int c = 0; c < np; c++) dob.Add((e, inserted ? -1 : nmd++, (hideParts ? 1u : (c < (np + 1) / 2 ? 4u : 1u)) | (inserted ? 8u : 0u)));
			if (metal != null)
				for (int c = 0; c < metal.First[e + 1] - metal.First[e]; c++) dob.Add((e, inserted ? -1 : nmd++, 1u | (inserted ? 8u : 0u)));
		}
		const int hs = 80;
		var b = new byte[hs + nj * 64 + dob.Count * 16];
		W(b, 0, 0x5042544D); W(b, 4, 1); W(b, 8, hs); W(b, 12, 64); W(b, 16, 16); W(b, 36, nj); W(b, 40, dob.Count);
		W(b, 48, dob.Count(d => (d.fl & 0x10) == 0)); W(b, 52, 0x10 | (metalDraw || hideGroup0 ? 0x40 : 0));
		for (int e = 0; e < nj; e++)
		{
			int o = hs + e * 64; bool inserted = e >= body.JointCount;
			Wf(b, o, 1f); Wf(b, o + 20, 1f); Wf(b, o + 40, 1f);
			W(b, o + 48, e); W(b, o + 52, inserted ? -1 : e); W(b, o + 56, parts != null ? parts.Parent[e] : body.Parent[e]); W(b, o + 60, inserted ? 2 : 0);
		}
		int dob0 = hs + nj * 64;
		for (int d = 0; d < dob.Count; d++)
		{
			int o = dob0 + d * 16;
			W(b, o, dob[d].e); W(b, o + 4, dob[d].mi); W(b, o + 8, d); W(b, o + 12, (int)dob[d].fl);
		}
		return b;
	}

	// ---------------------------------------------------------------- FighterRenderer.RenderFighter's reads, replicated

	/// <summary>BuildSkin's visibility (by DObj model_index), then Kirby's chain-position rule when the snapshot has appended DObjs
	/// (FighterRenderer.cs, "kirbyParts"): vis = the base meshes the old renderer asked for a box.</summary>
	static bool RendererBase(byte[] pose, MtbmModel body, bool[] vis)
	{
		int Hh(int o) => BitConverter.ToInt32(pose, o);
		int hs = Hh(8), nj = Hh(36), nd = Hh(40), dob = hs + nj * 64;
		Array.Clear(vis);
		for (int d = 0; d < nd; d++)
		{
			int o = dob + d * 16, mi = Hh(o + 4);
			uint fl = BitConverter.ToUInt32(pose, o + 12);
			if (mi < 0 || mi >= body.Meshes.Length || mi >= vis.Length) continue;
			if ((fl & (0x10 | 0x8)) != 0 || (fl & 0x4) == 0) continue;
			if (body.Meshes[mi].SkinMode == 2) continue;
			vis[mi] = true;
		}
		return KC.HasAppended(pose, body) && KC.BodyVisibility(pose, body, vis) > 0;
	}

	/// <summary>FighterRenderer.BuildSkin's S for the entries that map to the body (non-inserted): S[mi] = W * IBM[mi].</summary>
	static void BodyS(byte[] pose, MtbmModel body, float[] S)
	{
		int Hh(int o) => BitConverter.ToInt32(pose, o);
		int hs = Hh(8), nj = Hh(36);
		Array.Clear(S);
		for (int e = 0; e < nj; e++)
		{
			int o = hs + e * 64, mi = Hh(o + 52);
			if ((BitConverter.ToUInt32(pose, o + 60) & 0x2) != 0 || mi < 0 || mi >= body.JointCount) continue;
			float[] I = body.Ibm[mi];
			for (int r = 0; r < 3; r++)
			{
				float w0 = BitConverter.ToSingle(pose, o + r * 16), w1 = BitConverter.ToSingle(pose, o + r * 16 + 4), w2 = BitConverter.ToSingle(pose, o + r * 16 + 8), w3 = BitConverter.ToSingle(pose, o + r * 16 + 12);
				for (int c = 0; c < 4; c++) S[mi * 12 + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
			}
		}
	}

	/// <summary>FighterRenderer.Skin's bounds (x, y of every skinned vertex of the visible meshes).</summary>
	static void Bounds(MtbmModel model, bool[] vis, float[] S, ref Vector4 box)
	{
		int nmj = model.JointCount;
		for (int mi = 0; mi < model.Meshes.Length; mi++)
		{
			if (!vis[mi]) continue;
			MtbmMesh me = model.Meshes[mi];
			for (int v = 0; v < me.VertexCount; v++)
			{
				float x = me.Pos[v * 3], y = me.Pos[v * 3 + 1], z = me.Pos[v * 3 + 2], rx = 0, ry = 0;
				for (int k = 0; k < 8; k++)
				{
					float w = me.Weights[v * 8 + k];
					if (w == 0f) continue;
					int j = me.Joints[v * 8 + k];
					if (j >= nmj) continue;
					int b = j * 12;
					rx += w * (S[b] * x + S[b + 1] * y + S[b + 2] * z + S[b + 3]);
					ry += w * (S[b + 4] * x + S[b + 5] * y + S[b + 6] * z + S[b + 7]);
				}
				if (rx < box.X) box.X = rx;
				if (ry < box.Y) box.Y = ry;
				if (rx > box.Z) box.Z = rx;
				if (ry > box.W) box.W = ry;
			}
		}
	}

	static Vector4 EmptyBox => new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
	static bool Empty(Vector4 b) => b.X > b.Z;

	/// <summary>One frame of RenderFighter's Kirby path. oldOk: the box of the base meshes alone (the rule before u09c).</summary>
	sealed class Frame
	{
		public BodyDraw Draw; public MtbmModel Parts; public bool PartsCopy, OldOk, NewOk;
	}

	static Frame Render(KC.Resolver res, KC.PlainBody plain, string dir, int slot, byte[] pose, MtbmModel body, ref float[] ps, ref bool[] pv)
	{
		var f = new Frame();
		var vis = new bool[body.Meshes.Length + 64];
		var S = new float[Math.Max(64, body.JointCount) * 12];
		f.PartsCopy = RendererBase(pose, body, vis);
		BodyS(pose, body, S);
		var old = EmptyBox; Bounds(body, vis, S, ref old); f.OldOk = !Empty(old);
		f.Draw = KC.ChooseBody(res, plain, dir, slot, "Nr", pose, body, vis, f.PartsCopy, ref ps, ref pv, out f.Parts);
		var box = EmptyBox; Bounds(body, vis, S, ref box);
		if (f.Parts != null) Bounds(f.Parts, pv, ps, ref box);
		f.NewOk = !Empty(box);
		return f;
	}

	// ---------------------------------------------------------------- the worlds

	sealed class World
	{
		public string Name, Dir; public MtbmModel Body; public int BaseMetal;
		public readonly Dictionary<string, MtbmModel> Cache = new();
		public MtbmModel Load(string key, string path)
		{
			if (!Cache.TryGetValue(key, out MtbmModel m)) { m = File.Exists(path) ? MtbmModel.Load(path, null) : null; Cache[key] = m; }
			return m;
		}
		public KC.Resolver Resolver() => new((k, p) => Load(k, p));
		public KC.Shape Parts(string code) => KC.ReadShape(Path.Combine(Dir, "Kb", KC.PartsFile("Nr", code) + ".mtbm"));
		public KC.Shape Metal(string code) => KC.ReadShape(Path.Combine(Dir, "Kb", KC.MetalFile(code) + ".mtbm"));
	}

	/// <summary>A small Kirby (8 joints) and one file per copy of the real folder's naming, written to a temp folder.</summary>
	static World Fabricate(string root)
	{
		int[] body = { -1, 0, 1, 2, 2, 0, 5, 5 };
		WriteMtbm(Path.Combine(root, "Kb", "PlKbNr.mtbm"), 0, body, new[] { 0, 0, 0, 0, 3, 3, 6, 6, 6, 6 });
		// code: (parts meshes on joint 0, inserted joints' parents, meshes on each inserted joint, metal meshes on joint 0)
		var spec = new (string code, int meshes, int[] ins, int metal)[] { ("Dk", 6, new int[0], 2), ("Pr", 5, new[] { 0, 0 }, 1), ("Mt", 4, new[] { 0, 0, 8, 8 }, 2), ("Fc", 8, new[] { 0 }, 1), ("Gw", 7, new int[0], 0) };
		foreach (var (code, meshes, ins, metal) in spec)
		{
			int[] par = body.Concat(ins).ToArray();
			var mj = new List<int>(); for (int i = 0; i < meshes; i++) mj.Add(0); for (int i = 0; i < ins.Length; i++) mj.Add(body.Length + i);
			WriteMtbm(Path.Combine(root, "Kb", KC.PartsFile("Nr", code) + ".mtbm"), 0, par, mj.ToArray());
			if (metal > 0) WriteMtbm(Path.Combine(root, "Kb", KC.MetalFile(code) + ".mtbm"), 0, par, Enumerable.Repeat(0, metal).ToArray());
		}
		for (int k = 0; k < KindName.Length; k++)
			if (KC.HatCode(k) is string c && !PartsKinds.Contains(k)) WriteMtbm(Path.Combine(root, "Kb", KC.HatFile(c) + ".mtbm"), KC.SourceAttached, new[] { -1, 0 }, new[] { 0, 1, 1 });
		var w = new World { Name = "fabricated", Dir = root, BaseMetal = 2 };
		w.Body = MtbmModel.Load(Path.Combine(root, "Kb", "PlKbNr.mtbm"), null);
		return w;
	}

	static World Real()
	{
		string path = Path.Combine(RealModels, "Kb", "PlKbNr.mtbm");
		if (!File.Exists(path)) return null;
		var w = new World { Name = "real converted folder", Dir = RealModels, BaseMetal = 6 };
		w.Body = MtbmModel.Load(path, null);
		return w;
	}

	// ---------------------------------------------------------------- the suite

	static void Suite()
	{
		string tmp = Path.Combine(Path.GetTempPath(), "kbcopy-" + Guid.NewGuid().ToString("N"));
		try
		{
			World fab = Fabricate(tmp);
			CheckWorld(fab);
			CheckPlainBody(fab);
			CheckAllocations(fab);
			CheckMetalFighters(fab);
			CheckGameWatchWithoutMetal(fab);
			CheckSlotFaults();
			World real = Real();
			if (real == null) Console.WriteLine($"  REAL ASSETS NOT READABLE ({RealModels}): the real-folder block and the real snapshots are SKIPPED");
			else
			{
				CheckWorld(real);
				CheckRealSnapshots(real);
				CheckAllocations(real);
			}
		}
		finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
	}

	static void CheckWorld(World w)
	{
		Console.WriteLine($"-- {w.Name}: all 26 swallowed fighters");
		string empty = Path.Combine(Path.GetTempPath(), "kbcopy-empty-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(empty, "Kb"));
		int oldGaveUp = 0, valid = 0, drawsParts = 0;
		try
		{
			foreach (int kind in Kinds())
			{
				string who = $"{w.Name}: Kirby swallows {KindName[kind]}";
				bool parts = IsParts(kind);
				string code = KC.HatCode(kind);
				byte[] pose = parts ? BuildPose(w.Body, w.BaseMetal, w.Parts(code), w.Metal(code)) : BuildPose(w.Body, w.BaseMetal, null, null);
				float[] ps = new float[64 * 12]; bool[] pv = new bool[64];
				Frame f = Render(w.Resolver(), new KC.PlainBody(), w.Dir, 0, pose, w.Body, ref ps, ref pv);
				Check(who + ": the 3D view is valid", f.NewOk && f.Draw != BodyDraw.None, f.Draw.ToString());
				if (f.NewOk) valid++;
				if (!f.OldOk) oldGaveUp++;
				Check(who + ": parts copy detected exactly for the five", f.PartsCopy == parts);
				if (parts)
				{
					Check(who + ": the rule before gave up (base meshes have no bounds)", !f.OldOk);
					Check(who + ": drawn from the copy's own model " + KC.PartsFile("Nr", code), (f.Draw & BodyDraw.Parts) != 0 && f.Parts != null
						&& Path.GetFileNameWithoutExtension(f.Parts.Path) == KC.PartsFile("Nr", code), f.Parts?.Path ?? "null");
					if ((f.Draw & BodyDraw.Parts) != 0) drawsParts++;
					// the same copy with its files missing: Kirby as he was, never nothing
					var mem = new KC.PlainBody();
					byte[] plain = BuildPose(w.Body, w.BaseMetal, null, null);
					var rm = new KC.Resolver((k, p) => null);
					float[] ps2 = new float[64 * 12]; bool[] pv2 = new bool[64];
					Render(rm, mem, empty, 0, plain, w.Body, ref ps2, ref pv2);   // a plain frame first: Kirby is remembered
					Frame m = Render(rm, mem, empty, 0, pose, w.Body, ref ps2, ref pv2);
					Check(who + ": files missing -> Kirby is drawn as he was (valid view)", m.NewOk && m.Draw == BodyDraw.Plain && m.Parts == null, m.Draw.ToString());
					Frame n = Render(rm, new KC.PlainBody(), empty, 0, pose, w.Body, ref ps2, ref pv2);
					Check(who + ": files missing and Kirby never seen plain -> nothing to draw (reported, not invented)", !n.NewOk && n.Draw == BodyDraw.None);
				}
				else
				{
					Check(who + ": the base meshes are Kirby (rule unchanged)", f.OldOk && f.Draw == BodyDraw.Base, f.Draw.ToString());
					if (code != null)
					{
						// a hat is a separate tree: present or missing, Kirby's body is already in the view
						MtbmModel hat = w.Resolver().Hat(w.Dir, kind, out bool conv);
						Check(who + ": hat file " + KC.HatFile(code) + " converted and loaded", conv && hat != null && hat.Source == KC.SourceAttached);
						var hs = new float[64 * 12]; var hv = new bool[64];
						Check(who + ": hat sits on part 6", hat != null && KC.HatSkin(pose, hat, KC.HatPart, hs, hv));
						Frame h = Render(w.Resolver(), new KC.PlainBody(), empty, 0, pose, w.Body, ref ps, ref pv);
						MtbmModel gone = w.Resolver().Hat(empty, kind, out bool conv2);
						Check(who + ": hat missing -> Kirby still drawn, no hat", gone == null && !conv2 && h.NewOk && h.Draw == BodyDraw.Base);
					}
					else Check(who + ": Kirby has no copy (no hat code)", kind == 4);
				}
			}
		}
		finally { try { Directory.Delete(empty, true); } catch (IOException) { } }
		Check(w.Name + ": 26 fighters, all valid", valid == 26, valid.ToString());
		Check(w.Name + ": exactly the five parts copies gave up before", oldGaveUp == 5, oldGaveUp.ToString());
		Check(w.Name + ": the five are drawn from their own model", drawsParts == 5, drawsParts.ToString());
	}

	static void CheckPlainBody(World w)
	{
		Console.WriteLine("-- PlainBody (Kirby as he was)");
		var pb = new KC.PlainBody();
		var vis = new bool[w.Body.Meshes.Length + 64]; vis[1] = vis[3] = true;
		Check("restore before any remember is refused", !pb.Restore(0, w.Body, new bool[vis.Length]));
		pb.Remember(0, w.Body, vis);
		var got = new bool[vis.Length]; got[5] = true;
		Check("restore gives back the remembered meshes (and clears the rest)", pb.Restore(0, w.Body, got) && got[1] && got[3] && !got[5] && KC.Visible(got, got.Length) == 2);
		Check("another slot has nothing", !pb.Restore(1, w.Body, new bool[vis.Length]));
		MtbmModel otherBody = MtbmModel.Load(w.Body.Path, null);   // a reloaded or other-costume body is another instance: its meshes may differ
		Check("another body model (costume change) has nothing", !pb.Restore(0, otherBody, new bool[vis.Length]));
		pb.Clear();
		Check("clear forgets", !pb.Restore(0, w.Body, new bool[vis.Length]));
		pb.Remember(-1, w.Body, vis); pb.Remember(9, w.Body, vis);
		Check("slots out of range are ignored", !pb.Restore(-1, w.Body, new bool[vis.Length]) && !pb.Restore(9, w.Body, new bool[vis.Length]));
		// an all-hidden frame is not a memory worth restoring
		pb.Remember(2, w.Body, new bool[vis.Length]);
		Check("a remembered frame with nothing visible restores nothing", !pb.Restore(2, w.Body, new bool[vis.Length]));
		// metal Kirby (Stone) is not remembered
		var res = new KC.Resolver((k, p) => null); float[] ps = new float[12]; bool[] pv = new bool[4];
		var mem = new KC.PlainBody();
		byte[] stone = BuildPose(w.Body, w.BaseMetal, null, null, metalDraw: true);
		var v2 = new bool[w.Body.Meshes.Length + 64]; RendererBase(stone, w.Body, v2);
		KC.ChooseBody(res, mem, w.Dir, 0, "Nr", stone, w.Body, v2, false, ref ps, ref pv, out _);
		Check("Stone Kirby (metal draw flag) is not remembered", !mem.Restore(0, w.Body, new bool[v2.Length]));
		byte[] plain = BuildPose(w.Body, w.BaseMetal, null, null);
		RendererBase(plain, w.Body, v2);
		KC.ChooseBody(res, mem, w.Dir, 0, "Nr", plain, w.Body, v2, false, ref ps, ref pv, out _);
		Check("a plain frame is remembered", mem.Restore(0, w.Body, new bool[v2.Length]));
	}

	static void CheckAllocations(World w)
	{
		Console.WriteLine($"-- {w.Name}: allocations of the warm path");
		foreach (int kind in new[] { 3, 8 })
		{
			string code = KC.HatCode(kind);
			byte[] pose = IsParts(kind) ? BuildPose(w.Body, w.BaseMetal, w.Parts(code), w.Metal(code)) : BuildPose(w.Body, w.BaseMetal, null, null);
			KC.Resolver res = w.Resolver(); var plain = new KC.PlainBody();
			float[] ps = new float[64 * 12]; bool[] pv = new bool[64];
			var vis = new bool[w.Body.Meshes.Length + 64];
			bool pc = RendererBase(pose, w.Body, vis);
			for (int i = 0; i < 50; i++) KC.ChooseBody(res, plain, w.Dir, 0, "Nr", pose, w.Body, vis, pc, ref ps, ref pv, out _);
			long a0 = GC.GetAllocatedBytesForCurrentThread();
			for (int i = 0; i < 500; i++) { RendererBase(pose, w.Body, vis); KC.ChooseBody(res, plain, w.Dir, 0, "Nr", pose, w.Body, vis, pc, ref ps, ref pv, out _); }
			long grown = GC.GetAllocatedBytesForCurrentThread() - a0;   // before any string of the check is built
			Check($"{w.Name}: {KindName[kind]} frames allocate nothing once warm", grown == 0, grown.ToString());
		}
	}

	static byte[] Resource(string name)
	{
		using Stream s = typeof(KbCopyTests).Assembly.GetManifestResourceStream(name);
		if (s == null) return null;
		using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
	}

	/// <summary>Snapshots read from the installed melee_core.dll (tools/damage/fixtures; Kirby slot 0, the swallowed fighter in slot 1).</summary>
	static void CheckRealSnapshots(World w)
	{
		Console.WriteLine("-- real snapshots (the installed engine's own poses) against the real converted folder");
		foreach (var (name, parts, code, kind) in new[] { ("Dk", true, "Dk", 3), ("Gw", true, "Gw", 24), ("Mt", true, "Mt", 16), ("Pr", true, "Pr", 15), ("Fc", true, "Fc", 22),
			("HatMr", false, "Mr", 0), ("HatZd", false, "Zd", 19), ("Plain", false, null, 0) })
		{
			byte[] pose = Resource($"KirbyPose_{name}.bin");
			if (pose == null || pose.Length <= 80)
			{
				Console.WriteLine("SKIP fixture KirbyPose_" + name + ".bin is absent. TEST SKIP");
				continue;
			}
			string who = $"real snapshot Kirby / {(parts ? KindName[kind] + " copy" : name)}";
			float[] ps = new float[64 * 12]; bool[] pv = new bool[64];
			Frame f = Render(w.Resolver(), new KC.PlainBody(), w.Dir, 0, pose, w.Body, ref ps, ref pv);
			Check(who + ": the 3D view is valid", f.NewOk && f.Draw != BodyDraw.None, f.Draw.ToString());
			if (parts)
			{
				var vis = new bool[w.Body.Meshes.Length + 64];
				Check(who + ": parts copy (nd " + BitConverter.ToInt32(pose, 40) + ", " + (BitConverter.ToInt32(pose, 40) - 48) + " appended DObjs)", RendererBase(pose, w.Body, vis));
				Check(who + ": every base mesh is hidden by Melee (old rule: 'no visible mesh')", KC.Visible(vis, w.Body.Meshes.Length) == 0 && !f.OldOk);
				Check(who + ": drawn from " + KC.PartsFile("Nr", code), f.Parts != null && Path.GetFileNameWithoutExtension(f.Parts.Path) == KC.PartsFile("Nr", code), f.Parts?.Path ?? "null");
				// the synthetic pose of the same copy agrees with the real one on every count the resolver tests
				byte[] syn = BuildPose(w.Body, w.BaseMetal, w.Parts(code), w.Metal(code));
				Check(who + ": the synthetic pose has the real snapshot's joint, DObj and model-DObj counts",
					BitConverter.ToInt32(syn, 36) == BitConverter.ToInt32(pose, 36) && BitConverter.ToInt32(syn, 40) == BitConverter.ToInt32(pose, 40) && BitConverter.ToInt32(syn, 48) == BitConverter.ToInt32(pose, 48));
			}
			else Check(who + ": the base meshes are Kirby", f.OldOk && f.Draw == BodyDraw.Base && !f.PartsCopy, f.Draw.ToString());
		}
	}

	// ---------------------------------------------------------------- g23 metal box and one throwing slot

	/// <summary>FighterRenderer.HoldFrames: at this many frames of "no visible mesh" the Terraria player is shown.</summary>
	const int MetalHoldFrames = 20;

	static bool BodyBox(byte[] pose, MtbmModel body, bool[] vis)
	{
		var S = new float[Math.Max(1, body.JointCount) * 12];
		BodyS(pose, body, S);
		var box = EmptyBox;
		Bounds(body, vis, S, ref box);
		return !Empty(box);
	}

	/// <summary>Kirby, Mario and Mr. Game &amp; Watch as fighters (their own body, not a copy). A normal frame is remembered.
	/// The next frames are metal: group 0 flag 1, metal DObjs 0x14 with model_index -1, draw_flags PoseMetal. Apply restores
	/// a body box, so the renderer never takes NoView("no visible mesh") and the Terraria player does not come in.
	/// The cold start (nothing remembered) is UnhideBody alone. The two paths stay apart: the renderer falls through to
	/// UnhideBody when Apply restores nothing, and that would hide the restore mutant.</summary>
	static void CheckMetalFighters(World w)
	{
		Console.WriteLine("-- metal body box: Kirby, Mario, Mr. Game & Watch (no Terraria fallback)");
		string mr = Path.Combine(w.Dir, "Mr", "PlMrNr.mtbm");
		string gw = Path.Combine(w.Dir, "Gw", "PlGwNr.mtbm");
		WriteMtbm(mr, 0, new[] { -1, 0, 0 }, new[] { 0, 1, 1, 2 });
		WriteMtbm(gw, 0, new[] { -1, 0 }, new[] { 0, 0, 1 });
		var bodies = new (string name, int slot, MtbmModel body)[]
		{
			("Kirby", 0, w.Body),
			("Mario", 1, MtbmModel.Load(mr, null)),
			("Mr. Game & Watch", 2, MtbmModel.Load(gw, null)),
		};
		var mem = new MetalLook.Memory();
		foreach (var (name, slot, body) in bodies) CheckMetalBody(mem, name, slot, body);
	}

	static void CheckMetalBody(MetalLook.Memory mem, string name, int slot, MtbmModel body)
	{
		Check(name + ": body loaded", body != null && body.Meshes.Length > 1, body == null ? "null" : body.Meshes.Length.ToString());
		if (body == null || body.Meshes.Length == 0) return;
		byte[] normal = BuildPose(body, 0, null, null);
		byte[] metal = BuildPose(body, 2, null, null, hideGroup0: true);
		var vis = new bool[body.Meshes.Length];
		RendererBase(normal, body, vis);
		int normalShown = KC.Visible(vis, body.Meshes.Length);
		Check(name + ": a normal frame shows some meshes and not every mesh", normalShown > 0 && normalShown < body.Meshes.Length, normalShown.ToString());
		Check(name + ": a normal frame is remembered and not tinted", !MetalLook.Apply(mem, slot, body, BitConverter.ToUInt32(normal, 52), vis));
		uint metalFlags = BitConverter.ToUInt32(metal, 52);
		int streak = 0;
		bool terraria = false, box = true, tinted = true;
		for (int f = 0; f < MetalHoldFrames + 5; f++)
		{
			Array.Clear(vis);
			RendererBase(metal, body, vis);
			bool tint = MetalLook.Apply(mem, slot, body, metalFlags, vis);
			bool frameBox = tint && KC.Visible(vis, body.Meshes.Length) > 0 && BodyBox(metal, body, vis);
			if (!frameBox) { streak++; box = false; tinted = tinted && tint; }
			else streak = 0;
			if (streak >= MetalHoldFrames) terraria = true;
		}
		Check(name + ": metal body box exists, no Terraria fallback", box && tinted && !terraria, $"streak {streak}");
		var got = new bool[body.Meshes.Length];
		var want = new bool[body.Meshes.Length];
		RendererBase(normal, body, want);
		bool same = mem.Restore(slot, body, got);
		int shown = 0;
		for (int i = 0; i < body.Meshes.Length; i++)
		{
			if (got[i] != want[i]) same = false;
			if (got[i]) shown++;
		}
		Check(name + ": the metal frame is not what the memory stores", same && shown == normalShown && shown < body.Meshes.Length, shown.ToString());
		var cold = new MetalLook.Memory();
		streak = 0; terraria = false; box = true;
		int marked = 0, coldShown = 0;
		bool stored = false;
		for (int f = 0; f < MetalHoldFrames + 5; f++)
		{
			Array.Clear(vis);
			RendererBase(metal, body, vis);
			int n = MetalLook.UnhideBody(metal, body, vis);
			if (f == 0) marked = n;
			bool frameBox = n > 0 && KC.Visible(vis, body.Meshes.Length) == body.Meshes.Length && BodyBox(metal, body, vis);
			if (!frameBox) { streak++; box = false; }
			else streak = 0;
			if (streak >= MetalHoldFrames) terraria = true;
			coldShown = KC.Visible(vis, body.Meshes.Length);
			// A metal frame that already has meshes is not remembered (Apply returns before Remember).
			MetalLook.Apply(cold, slot, body, metalFlags, vis);
			if (cold.Restore(slot, body, new bool[body.Meshes.Length])) stored = true;
		}
		Check(name + ": cold metal start has a body box, stores nothing, no Terraria fallback",
			marked > 0 && coldShown == body.Meshes.Length && box && !stored && !terraria, $"marked {marked} shown {coldShown} streak {streak}");
	}

	/// <summary>Mr. Game &amp; Watch's copy has no PlKbCpGw_metal. PoseMetal hides the parts meshes. ChooseBody draws them
	/// and sets MetalLook, so the box is not empty and the Terraria player is not shown.</summary>
	static void CheckGameWatchWithoutMetal(World w)
	{
		Console.WriteLine("-- Mr. Game & Watch copy, metal, no _metal file");
		var res = w.Resolver();
		byte[] pose = BuildPose(w.Body, w.BaseMetal, w.Parts("Gw"), null, metalDraw: true, hideParts: true);
		float[] ps = new float[64 * 12];
		bool[] pv = new bool[64];
		int streak = 0;
		bool terraria = false, ok = true;
		for (int f = 0; f < MetalHoldFrames + 5; f++)
		{
			Frame fr = Render(res, new KC.PlainBody(), w.Dir, 0, pose, w.Body, ref ps, ref pv);
			bool frameOk = fr.NewOk && (fr.Draw & BodyDraw.MetalLook) != 0 && (fr.Draw & BodyDraw.Parts) != 0
				&& fr.Parts != null && Path.GetFileNameWithoutExtension(fr.Parts.Path) == KC.PartsFile("Nr", "Gw");
			if (!frameOk) { streak++; ok = false; }
			else streak = 0;
			if (streak >= MetalHoldFrames) terraria = true;
		}
		Check("Mr. Game & Watch without _metal: a body box exists (MetalLook), no Terraria fallback", ok && !terraria, $"streak {streak}");
		Check("Mr. Game & Watch has no _metal file", res.MetalOf(w.Dir, 0) == null);
	}

	/// <summary>The same branch FighterRenderer.DrawSlot uses. draw() is RenderFighter. A throw that is not a dead device
	/// arms SlotFault and does not set failed; the caller's loop then still draws the other slots.</summary>
	static bool EnterSlot(SlotFault.Fault[] fault, long frame, ref bool failed, ref string model, HashSet<string> warned, int slot, Action draw)
	{
		if (SlotFault.InBackoff(fault, slot, frame)) return false;
		try
		{
			draw();
			SlotFault.Clear(fault, slot);
			return true;
		}
		catch (Exception e)
		{
			if (SlotFault.DeviceDead(e, false)) { failed = true; return false; }
			SlotFault.Arm(fault, slot, frame, ref model, ref failed, e, out string key, out _);
			if (key != null) warned.Add(key);
			return false;
		}
	}

	static string OnlyKey(HashSet<string> warned)
	{
		string got = null;
		foreach (string k in warned) got = k;
		return got;
	}

	static void CheckSlotFaults()
	{
		Console.WriteLine("-- one throwing model: the other slots, the back-off, the log once");
		Check("back-off starts at 30 frames and caps at 240", SlotFault.FaultFirst == 30 && SlotFault.FaultMax == 240, $"{SlotFault.FaultFirst}/{SlotFault.FaultMax}");
		const string path = "Kb/PlKbNr.mtbm";
		var fault = new SlotFault.Fault[4];
		bool failed = false;
		string model = "Kb";
		var warned = new HashSet<string>();
		EnterSlot(fault, 0, ref failed, ref model, warned, 0, () => { model = path; throw new InvalidOperationException("throwing model"); });
		int others = 0;
		for (int slot = 1; slot <= 2; slot++)
		{
			string keep = "Fx";
			if (!failed && EnterSlot(fault, 0, ref failed, ref keep, warned, slot, () => { })) others++;
		}
		Check("a throwing model on one slot: the other slots still draw", others == 2 && !failed, $"others {others} failed {failed}");
		var again = new SlotFault.Fault[4];
		failed = false;
		model = "Kb";
		warned = new HashSet<string>();
		int entered = 0;
		void Boom() { model = path; entered++; throw new InvalidOperationException("throwing model"); }
		long frame = 0;
		EnterSlot(again, frame, ref failed, ref model, warned, 0, Boom);
		Check("the first throw waits 30 frames", again[0].Wait == 30 && again[0].Until == frame + 30, $"wait {again[0].Wait} until {again[0].Until}");
		int during = 0;
		for (frame = 1; frame < 30; frame++)
		{
			int before = entered;
			EnterSlot(again, frame, ref failed, ref model, warned, 0, Boom);
			during += entered - before;
		}
		Check("back-off: the throwing model is not drawn again while it waits", during == 0, during.ToString());
		frame = 30;
		int beforeSecond = entered;
		EnterSlot(again, frame, ref failed, ref model, warned, 0, Boom);
		Check("the wait ends on the frame it named", entered == beforeSecond + 1, $"{entered - beforeSecond}");
		Check("the second throw waits 60 frames", again[0].Wait == 60 && again[0].Until == frame + 60, $"wait {again[0].Wait} until {again[0].Until}");
		Check("log once: drawfail0 and the model path, one entry after two throws",
			warned.Count == 1 && OnlyKey(warned) == "drawfail0:" + path, OnlyKey(warned) + " x" + warned.Count);
		var waits = new List<int> { again[0].Wait };
		while (waits.Count < 5)
		{
			frame = again[0].Until > frame ? again[0].Until : frame + 1;
			EnterSlot(again, frame, ref failed, ref model, warned, 0, Boom);
			waits.Add(again[0].Wait);
		}
		Check("the wait doubles and then stays at 240", waits[0] == 60 && waits[1] == 120 && waits[2] == 240 && waits[3] == 240 && waits[4] == 240, string.Join(",", waits));
		var dead = new SlotFault.Fault[4];
		failed = false;
		model = "Mr";
		int deadOthers = 0;
		EnterSlot(dead, 0, ref failed, ref model, new HashSet<string>(), 0, () => throw new DeviceLostException("lost"));
		if (!failed) deadOthers++;
		Check("a lost device stops every slot and does not back off", failed && deadOthers == 0 && dead[0].Until == 0 && dead[0].Wait == 0, $"failed {failed} until {dead[0].Until}");
		bool deadRule = SlotFault.DeviceDead(new DeviceLostException("x"), false)
			&& SlotFault.DeviceDead(new DeviceNotResetException("x"), false)
			&& SlotFault.DeviceDead(new ObjectDisposedException("GraphicsDevice"), true)
			&& !SlotFault.DeviceDead(new ObjectDisposedException("GraphicsDevice"), false)
			&& SlotFault.DeviceDead(new DeviceRemovedProbe(), false)
			&& SlotFault.DeviceDead(new Exception("DXGI_ERROR_DEVICE_REMOVED"), false)
			&& SlotFault.DeviceDead(new Exception("DXGI_ERROR_DEVICE_RESET"), false)
			&& SlotFault.DeviceDead(new Exception("DXGI_ERROR_DEVICE_HUNG"), false)
			&& SlotFault.DeviceDead(new Exception("the device was removed"), false)
			&& SlotFault.DeviceDead(new Exception("Device Lost"), false)
			&& SlotFault.DeviceDead(new Exception("outer", new DeviceNotResetException("inner")), false)
			&& !SlotFault.DeviceDead(new InvalidOperationException("throwing model"), false);
		Check("a dead device is DeviceLost, DeviceNotReset, a disposed device, a device-lost name, or a DXGI / device-lost message", deadRule);
	}

	sealed class DeviceRemovedProbe : Exception
	{
	}

	// ---------------------------------------------------------------- the real engine

	static void Rc(int n) { if (n < 0) throw new Exception("native " + n + " " + MeleeCore.LastError()); }
	static MtbPad Pad(PadButton b = PadButton.None, int sx = 0, int sy = 0) => EnginePad.FromRaw(new MeleePad { Buttons = b, StickX = sx, StickY = sy });

	/// <summary>
	/// Kirby (character kind 4, slot 0) inhales and swallows each of the 26 fighters (slot 1, 16 u away, B held 110 frames then down:
	/// u09 / u09b host script); every frame's pose goes through the renderer's reads and KirbyCopyModels.ChooseBody against the real
	/// converted folder. The view must be valid on every frame; the base meshes alone (the rule before) must give up exactly on the
	/// frames of the five parts copies.
	/// </summary>
	static void EngineSuite(string dll, string files)
	{
		World w = Real();
		if (w == null)
		{
			Console.WriteLine("SKIP engine suite: converted models are absent (" + RealModels + "). TEST SKIP");
			return;
		}
		if (string.IsNullOrWhiteSpace(dll) || !File.Exists(dll))
		{
			Console.WriteLine("SKIP engine suite: melee_core.dll is absent. TEST SKIP");
			return;
		}
		if (!MeleeCore.TryLoad(dll, out string why))
		{
			Console.WriteLine("SKIP engine suite: " + why + " TEST SKIP");
			return;
		}
		Rc(MeleeCore.Handshake(2)); MeleeCore.SetVerbose(0);
		var pads = new MtbPad[4];
		var kindsSeen = new HashSet<int>();
		int partsKinds = 0, total = 0;
		for (int ck = 0; ck < 26; ck++)
		{
			Rc(MeleeCore.Reset()); Rc(MeleeCore.Init(files)); TryBind();
			Rc(MeleeCore.LoadCollision(new float[] { -200, 0, 200, 0 }, 2, new int[] { 0, 1, -1, -1, -1, -1, 1, 0 }, 1));
			Rc(MeleeCore.SetSlot(0, 4, 0, 20, 1)); Rc(MeleeCore.SetSlot(1, ck, 16, 20, -1));
			var m = Stamina(0); Rc(SetMatch(ref m)); Rc(MeleeCore.CreateFighters());
			Array.Clear(pads); for (int i = 0; i < 150; i++) Rc(MeleeCore.StepPads(pads, 4));
			Rc(MeleeCore.ReadStateSlot(1, out MtbFighterState vs));
			int kind = vs.FighterKind;
			kindsSeen.Add(kind);
			string who = $"engine: Kirby swallows {(kind >= 0 && kind < KindName.Length ? KindName[kind] : "kind " + kind)} (character kind {ck})";
			var res = w.Resolver(); var plain = new KC.PlainBody();
			var pose = new byte[65536]; float[] ps = new float[64 * 12]; bool[] pv = new bool[64];
			int frames = 0, copyFrames = 0, oldGaveUp = 0, newGaveUp = 0, partsDrawn = 0, plainDrawn = 0;
			string partsName = null;
			for (int f = 0; f < 300; f++)
			{
				pads[0] = f < 110 ? Pad(PadButton.B) : f == 120 ? Pad(PadButton.None, 0, -80) : default;
				Rc(MeleeCore.StepPads(pads, 4));
				int n = MeleeCore.ReadPose(0, MeleeCore.PoseWorld, pose, pose.Length);
				if (n < 0) continue;
				byte[] snap = pose.AsSpan(0, n).ToArray();
				Frame fr = Render(res, plain, w.Dir, 0, snap, w.Body, ref ps, ref pv);
				frames++;
				if (fr.PartsCopy) copyFrames++;
				if (!fr.OldOk) oldGaveUp++;
				if (!fr.NewOk) newGaveUp++;
				if ((fr.Draw & BodyDraw.Parts) != 0) { partsDrawn++; partsName ??= Path.GetFileNameWithoutExtension(fr.Parts.Path); }
				if ((fr.Draw & BodyDraw.Plain) != 0) plainDrawn++;
			}
			bool parts = IsParts(kind);
			if (parts) partsKinds++;
			total += frames;
			Check(who + ": 300 frames read", frames == 300, frames.ToString());
			Check(who + ": the view is valid on every frame", newGaveUp == 0, $"{newGaveUp} frames without a mesh");
			Check(who + ": copy frames only for the five parts copies", (copyFrames > 0) == parts, copyFrames.ToString());
			if (parts)
			{
				Check(who + ": the rule before gave up on every copy frame", oldGaveUp == copyFrames && copyFrames > 0, $"{oldGaveUp}/{copyFrames}");
				Check(who + ": drawn from its own model on every copy frame (never the plain fallback)", partsDrawn == copyFrames && plainDrawn == 0, $"{partsDrawn}/{copyFrames}, plain {plainDrawn}");
				Check(who + ": the model is " + KC.PartsFile("Nr", KC.HatCode(kind)), partsName == KC.PartsFile("Nr", KC.HatCode(kind)), partsName ?? "null");
			}
			else Check(who + ": the base meshes alone never gave up", oldGaveUp == 0, oldGaveUp.ToString());
			Console.WriteLine($"  {who}: frames {frames}, copy frames {copyFrames}, rule-before gave up {oldGaveUp}, now {newGaveUp}");
		}
		Check("26 distinct fighters were swallowed (Nana has no select-screen slot)", kindsSeen.Count == 26 && !kindsSeen.Contains(11), kindsSeen.Count.ToString());
		Check("five parts copies met", partsKinds == 5, partsKinds.ToString());
		Console.WriteLine($"  {total} engine frames through ChooseBody");
	}
}
