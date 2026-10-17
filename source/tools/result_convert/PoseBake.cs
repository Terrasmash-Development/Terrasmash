// SPDX-License-Identifier: GPL-3.0-or-later
// PoseBake -- agent:match-end, 2026-10-10. Bakes a fighter animation of the user's own files (a figatree of GmRstM??.dat or
// Pl??AJ.dat applied to the joints of Pl??Nr.dat) into joint world matrices per frame, in the model's pre-order joint list
// (the .mtbm's joint order == the DLL's model_index), plus the DObj visibility the fighter shows on each frame:
//   * figatree tracks sampled by HSDRaw's FOBJ_Player at each integer frame (HSD_FigaTree nodes are the joints in
//     pre-order); a channel without a track keeps the joint's own value;
//   * world = parent world x SRT (HSD's translate x rotate(Z*Y*X) x scale, the chain tools/model_convert uses for the bind);
//   * joint 0 gets the fighter's facing (ftPartSetRotY(fp, 0, pi/2 x facing)) and the model scale (attributes +0x8C);
//   * the script's "Animate Model" events put a model part (hands, faces) in a state: the part's joints take the joint's own
//     SRT then the state's AnimJoint at frame 0 (SBM_FighterData.ModelPartAnimations; HSDRawViewer's ModelPartAnimations);
//   * the dynamics (capes, hair, ties, tails: ftdynamics.c physics every frame) are NOT simulated: those joints keep the
//     animation's own values (DynamicJoints lists them);
//   * visibility as the game sets it up (ftParts / HSDRawViewer ScriptRenderer.ResetModelState): every DObj visible, each
//     high-poly struct of the costume on its object 0, every low-poly DObj hidden; then the action script's "struct vis
//     change" events (0x7C: struct, object) at their frames (synchronous / asynchronous timers).
// MTRA v1 (little-endian): header 128 B: magic "MTRA", version 1, n_joints, n_dobjs, n_anims, char_kind, model_scale,
//   name_tag_height, result_scale, facing, the results cameras' per-fighter numbers (gmresultplayer.c, by CharacterKind:
//   gmResultCharacterScaleData x0[8] and x20[4], gmResultCharacterData.slot_off[kind][0][4] and [1][4]), reserved x2;
//   then per anim: name 16 B (ASCII, zero padded), n_frames, loop,
//   n_events, reserved, n_frames x n_joints x 12 f32 (3x4 row-major, p' = M [x y z 1]), n_frames x ceil(n_dobjs / 8)
//   visibility bytes (bit d of byte d/8 = DObj d visible), n_events x (frame, kind, a, b) i32 (kind 1 = struct vis
//   change a -> object b, 2 = sound effect a, 3 = material animation a frame b, 4 = model part animation a -> b).
//   An optional victory-props tail (agent:kimi-victory-props) follows the animations: int n_sets, then per set name 16 B
//   and int n_props, then per prop model 32 B ("<code>/Pl<code>_art<i>.mtbm"), int attach joint (-1 = pinned to the
//   fighter's root), float scl, int frames, int loop, int joints, frames x joints x 12 f32 relative to the prop root.
//   The header stays version 1 and readers that stop after the animations keep working.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HSDRaw;
using HSDRaw.Common;
using HSDRaw.Common.Animation;
using HSDRaw.Melee.Pl;
using HSDRaw.Tools;

namespace ResultConvert
{
	sealed class BakedAnim
	{
		public string Name;
		public int Frames;
		public bool Loop;
		public float[] World;        // Frames x Joints x 12
		public byte[] Visible;       // Frames x VisBytes
		public readonly List<int[]> Events = new();
	}

	/// <summary>A victory-pose prop (ft_0BEC.c): an article the demo fighter holds or spawns. The mod draws the article's
	/// MTBM with W = RootXf x BakedWorld[j], RootXf = T(attach joint pos) x R(attach joint rotation, scale stripped)
	/// x S(scl) for a bone attach, or R_y(facing x pi/2) x S(scl) for a prop pinned to the fighter's root (the pills).</summary>
	sealed class BakedProp
	{
		public string Model;         // "<code>/Pl<code>_art<i>.mtbm" under the models dir
		public int AttachJoint = -1; // baked-anim joint index, -1 = pinned to the fighter's root position
		public float Scl;            // model_scaling x article x60_scale x the code's multiplier, in baked units
		public int Frames;
		public bool Loop;
		public int Joints;
		public float[] World;        // Frames x Joints x 12, relative to the prop root (rigid: inv(bind_attach) x bind[j])
	}

	sealed class BakedPropSet
	{
		public string Name;          // "Win1" / "Win2" / "Win3": played for the whole winning pose (the Wait loop included)
		public readonly List<BakedProp> Props = new();
	}

	sealed class FighterBake
	{
		public string Code;
		public int CharKind;
		public HSD_JOBJ Root;
		public List<HSD_JOBJ> Joints;
		public int[] Parent;
		public int DObjCount;
		public float ModelScale = 1f, NameTagHeight = 10f, ResultScale = 1f, Facing;
		public float[] CamX0 = new float[8], CamX20 = { 1f, 1f, 1f, 1f }, SlotOffX = new float[4], SlotOffY = new float[4];
		public SBM_FighterData Data;
		public readonly List<BakedAnim> Anims = new();
		public readonly List<BakedPropSet> PropSets = new();
		public readonly List<string> Notes = new();

		int VisBytes => (DObjCount + 7) / 8;

		public FighterBake(string code, int charKind, HSD_JOBJ root, SBM_FighterData data)
		{
			Code = code;
			CharKind = charKind;
			Root = root;
			Data = data;
			Joints = root.TreeList;
			Parent = new int[Joints.Count];
			var idx = new Dictionary<HSD_JOBJ, int>();
			for (int i = 0; i < Joints.Count; i++)
			{
				idx[Joints[i]] = i;
				Parent[i] = -1;
			}
			for (int i = 0; i < Joints.Count; i++)
				for (HSD_JOBJ c = Joints[i].Child; c != null; c = c.Next)
					if (idx.TryGetValue(c, out int ci))
						Parent[ci] = i;
			DObjCount = 0;
			foreach (HSD_JOBJ j in Joints)
				if (j.Dobj != null)
					DObjCount += j.Dobj.List.Count;
			try
			{
				ModelScale = data.Attributes._s.GetFloat(0x8C);
				NameTagHeight = data.Attributes._s.GetFloat(0xFC);
			}
			catch (Exception) { }
		}

		/// <summary>The default visibility of a fresh fighter (high-poly structs on object 0, low-poly hidden).</summary>
		public bool[] DefaultVisibility(int costume, out int[] structState)
		{
			var vis = Enumerable.Repeat(true, DObjCount).ToArray();
			var lt = Data?.ModelLookupTables;
			structState = Array.Empty<int>();
			if (lt?.CostumeVisibilityLookups == null || lt.CostumeVisibilityLookups.Length == 0)
				return vis;
			var c = lt.CostumeVisibilityLookups[Math.Clamp(costume, 0, lt.CostumeVisibilityLookups.Length - 1)];
			if (c.HighPoly != null)
			{
				structState = new int[c.HighPoly.Length];
				for (int s = 0; s < c.HighPoly.Length; s++)
					SetStruct(vis, c.HighPoly[s], 0);
			}
			if (c.LowPoly != null)
				for (int s = 0; s < c.LowPoly.Length; s++)
					SetStruct(vis, c.LowPoly[s], -1);
			// Fighter_Spawn also runs the character's OnDeath callback for demo fighters.
			// These defaults precede the demo action's model-state commands.
			int[] defaults = Code switch
			{
				"Pe" => costume == 1 ? new[] { 0, -1, 0, -1, 0, 0, -1 } : new[] { 0, 0, 0, -1, 0, -1, 0 },
				"Sk" => new[] { 0, -1 },
				"Fe" => new[] { 0, 0, -1 },
				"Gn" => new[] { 0, -1 },
				"Dk" => new[] { 0 },
				_ => Array.Empty<int>(),
			};
			if (c.HighPoly != null)
				for (int s = 0; s < Math.Min(defaults.Length, c.HighPoly.Length); s++)
				{
					SetStruct(vis, c.HighPoly[s], defaults[s]);
					structState[s] = defaults[s];
				}
			if (Code == "Gw")
			{
				// ftGw_Init_OnDeath: body/eyes/hands use state 0, optional action models start hidden.
				int[] initial = { 0, -1, 0, 0, -1, -1, -1, -1, -1, -1, -1 };
				if (c.HighPoly != null)
					for (int s = 0; s < Math.Min(initial.Length, c.HighPoly.Length); s++)
						SetStruct(vis, c.HighPoly[s], initial[s]);
				// ftGw_Init_OnLoad installs articles[10] as visibility lookup 4. It is a parts lookup,
				// not an article model; ftParts_80074D7C initially hides every accessory DObj in it.
				var extra = GameWatchItems();
				if (extra != null) foreach (var lookup in extra.Array) SetStruct(vis, lookup, -1);
			}
			return vis;
		}

		HSDArrayAccessor<SBM_LookupTable> GameWatchItems()
			=> Code == "Gw" ? Data?._s.GetReference<HSDAccessor>(0x48)?._s.GetReference<HSDArrayAccessor<SBM_LookupTable>>(10 * 4) : null;

		static void SetStruct(bool[] vis, SBM_LookupTable t, int obj)
		{
			var ents = t?.LookupEntries?.Array;
			if (ents == null)
				return;
			for (int o = 0; o < ents.Length; o++)
				foreach (byte d in ents[o].Entries ?? Array.Empty<byte>())
					if (d < vis.Length)
						vis[d] = o == obj;
		}

		/// <summary>
		/// The fighter script commands' layouts (code = opcode >> 2: name and parameter bit counts), from HSDLib's own
		/// descriptors (HSDRawViewer\Scripts\command_controls.yml + command_fighter.yml, MIT): a command is 6 bits of opcode
		/// then its parameters, big-endian, ByteSize = BitSize / 8.
		/// </summary>
		public static Dictionary<int, (string Name, int[] Bits, bool[] Signed)> Commands;

		public static void LoadCommands(string dir)
		{
			Commands = new Dictionary<int, (string, int[], bool[])>();
			foreach (string f in new[] { "command_controls.yml", "command_fighter.yml" })
			{
				string path = Path.Combine(dir, f);
				if (!File.Exists(path))
					throw new FileNotFoundException("subaction descriptors not found: " + path);
				int code = -1;
				string name = null;
				var bits = new List<int>();
				var signed = new List<bool>();
				void Flush()
				{
					if (code >= 0)
						Commands[code] = (name, bits.ToArray(), signed.ToArray());
					bits.Clear();
					signed.Clear();
				}
				foreach (string raw in File.ReadAllLines(path))
				{
					string l = raw.Trim().TrimStart((char)0xFEFF);
					if (l.StartsWith("- code:"))
					{
						Flush();
						code = int.Parse(l.Substring(7).Trim());
						name = null;
					}
					else if (l.StartsWith("name:") && name == null)
						name = l.Substring(5).Trim();
					else if (l.StartsWith("bitCount:"))
					{
						bits.Add(int.Parse(l.Substring(9).Trim()));
						signed.Add(false);
					}
					else if (l.StartsWith("signed:") && signed.Count > 0)
						signed[signed.Count - 1] = l.Contains("true");
				}
				Flush();
			}
		}

		static long Bits(byte[] d, int bitOff, int n)
		{
			long v = 0;
			for (int i = 0; i < n; i++)
			{
				int b = bitOff + i;
				v = (v << 1) | (uint)((d[b >> 3] >> (7 - (b & 7))) & 1);
			}
			return v;
		}

		/// <summary>The struct vis changes, sounds and the other demo events of an action script, with their frames.</summary>
		public static List<int[]> ScriptEvents(SBM_FighterAction act, List<string> notes)
		{
			var list = new List<int[]>();
			byte[] data = act?.SubAction?._s?.GetData();
			if (data == null || Commands == null)
				return list;
			int off = 0, time = 0;
			while (off < data.Length)
			{
				int code = data[off] >> 2;
				if (code == 0)
					break;
				if (!Commands.TryGetValue(code, out var cmd))
				{
					notes.Add($"unknown script code 0x{code << 2:X2} at {off} in {act.Name}: the rest is not read");
					break;
				}
				int bitsTotal = 6 + cmd.Bits.Sum();
				int size = Math.Max(4, bitsTotal / 8);
				if (off + size > data.Length)
					break;
				var p = new int[cmd.Bits.Length];
				int bo = off * 8 + 6;
				for (int i = 0; i < p.Length; i++)
				{
					long v = Bits(data, bo, cmd.Bits[i]);
					if (cmd.Signed[i] && cmd.Bits[i] < 64 && (v & (1L << (cmd.Bits[i] - 1))) != 0)
						v -= 1L << cmd.Bits[i];
					p[i] = (int)v;
					bo += cmd.Bits[i];
				}
				switch (code)
				{
					case 1: time += p.Length > 0 ? p[0] : 0; break;                            // synchronous timer: wait n frames
					case 2: time = p.Length > 0 ? Math.Max(time, p[0]) : time; break;           // asynchronous timer: until frame n
					case 31: list.Add(new[] { time, 1, p[0], p.Length > 2 ? p[2] : 0 }); break;   // Change Model State: struct -> object
					case 17: list.Add(new[] { time, 2, p.Length > 2 ? p[2] : -1, 0 }); break;    // Sound Effect: SFX ID
					case 38: list.Add(new[] { time, 5, p.Length > 1 ? p[1] : -1, p.Length > 2 ? p[2] : -1 }); break;   // Pseudo Random Sound Effect (first two)
					case 40: list.Add(new[] { time, 3, p.Length > 1 ? p[1] : 0, p.Length > 3 ? p[3] : 0 }); break;   // Animate Texture: material, frame
					case 41: list.Add(new[] { time, 4, p[0], p.Length > 1 ? p[1] : 0 }); break;   // Animate Model: body part -> state
				}
				off += size;
			}
			return list;
		}

		/// <summary>Bakes one figatree (a standalone archive whose root is the figatree) for this model.</summary>
		public BakedAnim Bake(string name, HSD_FigaTree tree, bool loop, int costume, List<int[]> events, float facing)
		{
			int nj = Joints.Count;
			// Non-looping HSD AObjs stop on the endpoint; loops wrap before sampling it.
			int frames = Math.Max(1, (int)Math.Ceiling(tree.FrameCount) + (loop ? 0 : 1));
			var nodes = tree.Nodes;
			if (nodes.Count != nj)
				Notes.Add($"{Code} {name}: figatree has {nodes.Count} nodes, the model {nj} joints (the first min of both are used)");
			// per joint: track type -> player
			var players = new List<Dictionary<JointTrackType, FOBJ_Player>>();
			for (int j = 0; j < nj; j++)
			{
				var d = new Dictionary<JointTrackType, FOBJ_Player>();
				if (j < nodes.Count)
					foreach (HSD_Track t in nodes[j].Tracks)
					{
						try { d[t.JointTrackType] = new FOBJ_Player(t.ToFOBJ()); }
						catch (Exception e) { Notes.Add($"{Code} {name} joint {j} track {t.JointTrackType}: {e.Message}"); }
					}
				players.Add(d);
			}
			var a = new BakedAnim { Name = name, Frames = frames, Loop = loop, World = new float[frames * nj * 12], Visible = new byte[frames * VisBytes] };
			if (events != null)
				a.Events.AddRange(events);
			bool[] baseVis = DefaultVisibility(costume, out _);
			var lt = Data?.ModelLookupTables;
			var hp = lt?.CostumeVisibilityLookups != null && lt.CostumeVisibilityLookups.Length > 0
				? lt.CostumeVisibilityLookups[Math.Clamp(costume, 0, lt.CostumeVisibilityLookups.Length - 1)].HighPoly : null;
			var w = new M3d[nj];
			var cumulativeScale = new float[nj, 3];
			var hasScale = new bool[nj];
			// model part animations (the "Animate Model" events: SBM_FighterData.ModelPartAnimations[part].Anims[state], frame 0,
			// on the part's joints, from the event's frame on; HSDRawViewer ScriptRenderer's ModelPartAnimations.Apply)
			var parts = Data?.ModelPartAnimations?.Array;
			var partOf = new Dictionary<int, (int Part, int Node)>();
			if (parts != null)
				for (int pi = 0; pi < parts.Length; pi++)
					foreach (byte e in parts[pi]?.Entries ?? Array.Empty<byte>())
						if (e < nj && !partOf.ContainsKey(e))
							partOf[e] = (pi, e - parts[pi].StartingBone);
			var partState = new int[parts?.Length ?? 0];
			for (int f = 0; f < frames; f++)
			{
				Array.Fill(partState, -1);
				// ftYs_Init_OnKnockbackExit: Fighter_Spawn initializes both hands to state 2.
				if (Code == "Ys" && partState.Length > 4)
				{
					partState[3] = 2;
					partState[4] = 2;
				}
				if (events != null)
					foreach (int[] e in events)
						if (e[1] == 4 && e[0] <= f && e[2] >= 0 && e[2] < partState.Length)
							partState[e[2]] = e[3];
				for (int j = 0; j < nj; j++)
				{
					HSD_JOBJ jo = Joints[j];
					var p = players[j];
					float V(JointTrackType k, float def) => p.TryGetValue(k, out FOBJ_Player pl) ? pl.GetValue(f) : def;
					float rx = V(JointTrackType.HSD_A_J_ROTX, jo.RX), ry = V(JointTrackType.HSD_A_J_ROTY, jo.RY), rz = V(JointTrackType.HSD_A_J_ROTZ, jo.RZ);
					float tx = V(JointTrackType.HSD_A_J_TRAX, jo.TX), ty = V(JointTrackType.HSD_A_J_TRAY, jo.TY), tz = V(JointTrackType.HSD_A_J_TRAZ, jo.TZ);
					float sx = V(JointTrackType.HSD_A_J_SCAX, jo.SX), sy = V(JointTrackType.HSD_A_J_SCAY, jo.SY), sz = V(JointTrackType.HSD_A_J_SCAZ, jo.SZ);
					if (partOf.TryGetValue(j, out var pn) && partState[pn.Part] >= 0)
						ApplyPart(parts[pn.Part], partState[pn.Part], pn.Node, jo, ref rx, ref ry, ref rz, ref tx, ref ty, ref tz, ref sx, ref sy, ref sz);
					if (j == 0)
					{
						// the fighter's root: its facing (ftPartSetRotY) and its scale; its position is the renderer's
						ry = MathF.PI * 0.5f * facing;
						sx = sy = sz = ModelScale;
						if (Code == "Gw") sx = Data.Attributes2._s.GetFloat(0);
						tx = ty = tz = 0f;
					}
					M3d local = M3d.Srt(sx, sy, sz, rx, ry, rz, tx, ty, tz);
					int parent = Parent[j];
					// HSD_JObjMakeMatrix / HSD_MtxSRT: compensate each matrix element for the
					// parent's cumulative scale before concatenation (essential for nonuniform scales).
					if (parent >= 0 && hasScale[parent])
						for (int r = 0; r < 3; r++)
							for (int c = 0; c < 3; c++)
								local.a[r * 4 + c] *= cumulativeScale[parent, c] / cumulativeScale[parent, r];
					bool inheritOnly = (((uint)jo.Flags) & 8) != 0;
					hasScale[j] = !inheritOnly || (parent >= 0 && hasScale[parent]);
					for (int c = 0; c < 3; c++)
						cumulativeScale[j, c] = (parent >= 0 && hasScale[parent] ? cumulativeScale[parent, c] : 1f)
							* (inheritOnly ? 1f : c == 0 ? sx : c == 1 ? sy : sz);
					w[j] = Parent[j] >= 0 ? w[Parent[j]] * local : local;
					int o = (f * nj + j) * 12;
					for (int k = 0; k < 12; k++)
						a.World[o + k] = (float)w[j].a[k];
				}
				// visibility of this frame: the base, then every struct vis change at or before it
				var vis = (bool[])baseVis.Clone();
				if (hp != null && events != null)
					foreach (int[] e in events.Where(e => e[1] == 1 && e[0] <= f))
						if (e[2] >= 0 && e[2] < hp.Length)
							SetStruct(vis, hp[e[2]], e[3]);
				// JObjUpdateFunc: NODE hides this joint; BRANCH hides its descendants as well.
				// Model-state commands only change DObj flags and cannot override a hidden JObj.
				var hidden = Joints.Select(j => (j.Flags & JOBJ_FLAG.HIDDEN) != 0).ToArray();
				for (int j = 0; j < nj; j++)
					foreach (var track in players[j])
					{
						if (track.Key == JointTrackType.HSD_A_J_NODE)
							hidden[j] = track.Value.GetValue(f) <= 0.5f;
						else if (track.Key == JointTrackType.HSD_A_J_BRANCH)
							for (int k = j; k < nj; k++)
							{
								int ancestor = k;
								while (ancestor != j && ancestor >= 0)
								{
									ancestor = Parent[ancestor];
									if (ancestor >= 0 && (Joints[ancestor].Flags & JOBJ_FLAG.INSTANCE) != 0)
										break;
								}
								if (ancestor == j && (k == j || (Joints[j].Flags & JOBJ_FLAG.INSTANCE) == 0))
									hidden[k] = track.Value.GetValue(f) <= 0.5f;
							}
					}
				int dobj = 0;
				for (int j = 0; j < nj; j++)
					if (Joints[j].Dobj != null)
						foreach (var d in Joints[j].Dobj.List)
						{
							if (hidden[j]) vis[dobj] = false;
							dobj++;
						}
				for (int d = 0; d < DObjCount; d++)
					if (vis[d])
						a.Visible[f * VisBytes + d / 8] |= (byte)(1 << (d % 8));
			}
			Anims.Add(a);
			return a;
		}

		/// <summary>A rigid prop (no item animation, e.g. the blaster and the bat): per-joint constant worlds relative to
		/// the article's attach joint. The game's attach (it_80274F48: an RObj REFTYPE_JOBJ pair on the article's
		/// bone_attach_id joint) replaces that joint's world with T(fighter part) x R(fighter part, columns normalized so
		/// the fighter's scale is dropped) x S(the item's own scale); the joints below keep their bind locals, so relative
		/// to the attach joint the worlds are constant inv(bind_attach) x bind[j] (the article's bind scales are 1 on the
		/// attach chains, so no scale term is lost).</summary>
		public BakedProp BakeRigidProp(string model, SBM_Article article, int fighterAttachJoint, float scl)
		{
			List<HSD_JOBJ> tree = article.Model.RootModelJoint.TreeList;
			// bind worlds down the pre-order tree
			var worlds = new M3d[tree.Count];
			for (int i = 0; i < tree.Count; i++)
			{
				var j = tree[i];
				var local = M3d.Srt(j.SX, j.SY, j.SZ, j.RX, j.RY, j.RZ, j.TX, j.TY, j.TZ);
				int p = -1;
				for (int k = 0; k < i; k++)
					for (HSD_JOBJ c = tree[k].Child; c != null; c = c.Next)
						if (c == j) { p = k; break; }
				worlds[i] = p >= 0 ? worlds[p] * local : local;
			}
			int attach = article.Model.BoneAttachID;
			if (attach < 0 || attach >= tree.Count) attach = 0;
			var inv = worlds[attach].Inv();
			var prop = new BakedProp { Model = model, AttachJoint = fighterAttachJoint, Scl = scl, Frames = 1, Joints = tree.Count, World = new float[tree.Count * 12] };
			for (int j = 0; j < tree.Count; j++)
			{
				M3d w = inv * worlds[j];
				for (int k = 0; k < 12; k++)
					prop.World[j * 12 + k] = (float)w.a[k];
			}
			return prop;
		}

		/// <summary>A prop with its own item animation that pins it to the fighter's root every frame (itDrMarioPill's
		/// on_accessory: translate = the owner's position, rotation y = facing x pi/2, root scale = the item scale): the
		/// pill's joint worlds relative to its root, one frame per animation frame; the root (joint 0) is identity, the
		/// renderer's RootXf replaces it. Channels without a track keep the joint's bind SRT (the engine re-inits the item
		/// from its joint desc on every state change, lb_8000B804). The variant matanim is wiped by the second
		/// Item_80268E5C of itDrMarioPill_802C09C4 (HSD_JObjRemoveAnimAll removes material anims too), so the pills keep
		/// their default material: nothing to bake for the color.</summary>
		public BakedProp BakeAnimatedProp(string model, SBM_Article article, int fighterAttachJoint, float scl, SBM_ItemState state, bool loop)
		{
			List<HSD_JOBJ> tree = article.Model.RootModelJoint.TreeList;
			List<HSD_AnimJoint> nodes = state.AnimJoint.TreeList;
			var players = new List<Dictionary<JointTrackType, FOBJ_Player>>();
			float end = 0f;
			foreach (HSD_AnimJoint n in nodes)
			{
				var d = new Dictionary<JointTrackType, FOBJ_Player>();
				if (n.AOBJ != null)
				{
					end = Math.Max(end, n.AOBJ.EndFrame);
					for (HSD_FOBJDesc fo = n.AOBJ.FObjDesc; fo != null; fo = fo.Next)
						try { d[(JointTrackType)fo.TrackType] = new FOBJ_Player(fo); }
						catch (Exception) { }
				}
				players.Add(d);
			}
			int frames = Math.Max(1, (int)Math.Ceiling(end) + (loop ? 0 : 1));
			var prop = new BakedProp { Model = model, AttachJoint = fighterAttachJoint, Scl = scl, Frames = frames, Loop = loop, Joints = tree.Count, World = new float[frames * tree.Count * 12] };
			for (int f = 0; f < frames; f++)
			{
				var w = new M3d[tree.Count];
				for (int j = 0; j < tree.Count; j++)
				{
					HSD_JOBJ jo = tree[j];
					float V(JointTrackType k, float def) => j < players.Count && players[j].TryGetValue(k, out FOBJ_Player pl) ? pl.GetValue(f) : def;
					float rx = V(JointTrackType.HSD_A_J_ROTX, jo.RX), ry = V(JointTrackType.HSD_A_J_ROTY, jo.RY), rz = V(JointTrackType.HSD_A_J_ROTZ, jo.RZ);
					float tx = V(JointTrackType.HSD_A_J_TRAX, jo.TX), ty = V(JointTrackType.HSD_A_J_TRAY, jo.TY), tz = V(JointTrackType.HSD_A_J_TRAZ, jo.TZ);
					float sx = V(JointTrackType.HSD_A_J_SCAX, jo.SX), sy = V(JointTrackType.HSD_A_J_SCAY, jo.SY), sz = V(JointTrackType.HSD_A_J_SCAZ, jo.SZ);
					var local = M3d.Srt(sx, sy, sz, rx, ry, rz, tx, ty, tz);
					if (j == 0) local = M3d.I(); // the root's world is the renderer's RootXf
					int p = -1;
					for (int k = 0; k < j; k++)
						for (HSD_JOBJ c = tree[k].Child; c != null; c = c.Next)
							if (c == tree[j]) { p = k; break; }
					w[j] = p >= 0 ? w[p] * local : local;
					int o = (f * tree.Count + j) * 12;
					for (int k = 0; k < 12; k++)
						prop.World[o + k] = (float)w[j].a[k];
				}
			}
			return prop;
		}

		/// <summary>A model part's state on one of its joints: the joint's own SRT, then the state's AnimJoint tracks at frame 0.</summary>
		static void ApplyPart(SBM_ModelPart part, int state, int node, HSD_JOBJ jo, ref float rx, ref float ry, ref float rz,
		                      ref float tx, ref float ty, ref float tz, ref float sx, ref float sy, ref float sz)
		{
			var anims = part?.Anims?.Array;
			if (anims == null || state < 0 || state >= anims.Length || anims[state] == null)
				return;
			var list = anims[state].TreeList;
			if (node < 0 || node >= list.Count || list[node]?.AOBJ?.FObjDesc == null)
				return;
			rx = jo.RX; ry = jo.RY; rz = jo.RZ; tx = jo.TX; ty = jo.TY; tz = jo.TZ; sx = jo.SX; sy = jo.SY; sz = jo.SZ;
			for (HSD_FOBJDesc fo = list[node].AOBJ.FObjDesc; fo != null; fo = fo.Next)
			{
				float v;
				try { v = new FOBJ_Player(fo).GetValue(0); }
				catch (Exception) { continue; }
				switch ((JointTrackType)fo.TrackType)
				{
					case JointTrackType.HSD_A_J_ROTX: rx = v; break;
					case JointTrackType.HSD_A_J_ROTY: ry = v; break;
					case JointTrackType.HSD_A_J_ROTZ: rz = v; break;
					case JointTrackType.HSD_A_J_TRAX: tx = v; break;
					case JointTrackType.HSD_A_J_TRAY: ty = v; break;
					case JointTrackType.HSD_A_J_TRAZ: tz = v; break;
					case JointTrackType.HSD_A_J_SCAX: sx = v; break;
					case JointTrackType.HSD_A_J_SCAY: sy = v; break;
					case JointTrackType.HSD_A_J_SCAZ: sz = v; break;
				}
			}
		}

		/// <summary>The joints moved by the fighter's dynamics (SBM_FighterData.Physics: each chain from its bone, one joint per
		/// parameter set: capes, hair, ties, tails), which a bake cannot follow (ftdynamics.c runs physics every frame).</summary>
		public List<int> DynamicJoints()
		{
			var list = new List<int>();
			var descs = Data?.Physics?.DynamicDesc?.Array;
			if (descs == null)
				return list;
			foreach (var d in descs.Take(Data.Physics.DynamicDescCount))
			{
				int n = d?._s.GetInt32(8) ?? 0;
				HSD_JOBJ joint = d != null && d.BoneIndex >= 0 && d.BoneIndex < Joints.Count ? Joints[d.BoneIndex] : null;
				// lb_8000FD48 walks child pointers, not consecutive preorder indices.
				for (int k = 0; k < n && joint != null; k++, joint = joint.Child)
					list.Add(Joints.IndexOf(joint));
			}
			return list;
		}

		public void Write(string path)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			using var b = new BinaryWriter(File.Create(path));
			b.Write(0x4152544D);   // "MTRA"
			b.Write(1);
			b.Write(Joints.Count);
			b.Write(DObjCount);
			b.Write(Anims.Count);
			b.Write(CharKind);
			b.Write(ModelScale);
			b.Write(NameTagHeight);
			b.Write(ResultScale);
			b.Write(Facing);
			foreach (float[] t in new[] { CamX0, CamX20, SlotOffX, SlotOffY })
				foreach (float v in t)
					b.Write(v);
			b.Write(0);
			b.Write(0);
			foreach (BakedAnim a in Anims)
			{
				var name = new byte[16];
				Encoding.ASCII.GetBytes(a.Name, 0, Math.Min(15, a.Name.Length), name, 0);
				b.Write(name);
				b.Write(a.Frames);
				b.Write(a.Loop ? 1 : 0);
				b.Write(a.Events.Count);
				b.Write(0);
				foreach (float v in a.World)
					b.Write(v);
				b.Write(a.Visible);
				foreach (int[] e in a.Events)
					for (int k = 0; k < 4; k++)
						b.Write(e[k]);
			}
			if (PropSets.Count > 0)
			{
				// victory props (ft_0BEC.c), appended: count, then per set name16, count, then per prop model32,
				// attach joint (-1 = pinned to the fighter's root), scl, frames, loop, joints, frames x joints x 12 f32.
				// Readers that stop after the animations (older builds) ignore the tail and keep working.
				b.Write(PropSets.Count);
				foreach (BakedPropSet ps in PropSets)
				{
					var pname = new byte[16];
					Encoding.ASCII.GetBytes(ps.Name, 0, Math.Min(15, ps.Name.Length), pname, 0);
					b.Write(pname);
					b.Write(ps.Props.Count);
					foreach (BakedProp p in ps.Props)
					{
						var mn = new byte[32];
						Encoding.ASCII.GetBytes(p.Model, 0, Math.Min(31, p.Model.Length), mn, 0);
						b.Write(mn);
						b.Write(p.AttachJoint);
						b.Write(p.Scl);
						b.Write(p.Frames);
						b.Write(p.Loop ? 1 : 0);
						b.Write(p.Joints);
						foreach (float v in p.World)
							b.Write(v);
					}
				}
			}
		}
	}

	/// <summary>A 3x4 affine matrix in double (rows), p' = M [x y z 1].</summary>
	sealed class M3d
	{
		public readonly double[] a = new double[12];

		public static M3d Srt(double sx, double sy, double sz, double rx, double ry, double rz, double tx, double ty, double tz)
		{
			double sX = Math.Sin(rx), cX = Math.Cos(rx), sY = Math.Sin(ry), cY = Math.Cos(ry), sZ = Math.Sin(rz), cZ = Math.Cos(rz);
			var m = new M3d();
			m.a[0] = sx * (cY * cZ); m.a[4] = sx * (cY * sZ); m.a[8] = sx * (-sY);
			m.a[1] = sy * (sX * sY * cZ - cX * sZ); m.a[5] = sy * (sX * sY * sZ + cX * cZ); m.a[9] = sy * (sX * cY);
			m.a[2] = sz * (cX * sY * cZ + sX * sZ); m.a[6] = sz * (cX * sY * sZ - sX * cZ); m.a[10] = sz * (cX * cY);
			m.a[3] = tx; m.a[7] = ty; m.a[11] = tz;
			return m;
		}

		public static M3d I()
		{
			var m = new M3d();
			m.a[0] = m.a[5] = m.a[10] = 1;
			return m;
		}

		public M3d Inv()
		{
			double a00 = a[0], a01 = a[1], a02 = a[2], a10 = a[4], a11 = a[5], a12 = a[6], a20 = a[8], a21 = a[9], a22 = a[10];
			double c00 = a11 * a22 - a12 * a21, c01 = a02 * a21 - a01 * a22, c02 = a01 * a12 - a02 * a11;
			double c10 = a12 * a20 - a10 * a22, c11 = a00 * a22 - a02 * a20, c12 = a02 * a10 - a00 * a20;
			double c20 = a10 * a21 - a11 * a20, c21 = a01 * a20 - a00 * a21, c22 = a00 * a11 - a01 * a10;
			double d = 1.0 / (a00 * c00 + a01 * c10 + a02 * c20);
			var r = new M3d();
			r.a[0] = c00 * d; r.a[1] = c01 * d; r.a[2] = c02 * d; r.a[4] = c10 * d; r.a[5] = c11 * d; r.a[6] = c12 * d;
			r.a[8] = c20 * d; r.a[9] = c21 * d; r.a[10] = c22 * d;
			for (int i = 0; i < 3; i++)
				r.a[i * 4 + 3] = -(r.a[i * 4] * a[3] + r.a[i * 4 + 1] * a[7] + r.a[i * 4 + 2] * a[11]);
			return r;
		}

		public static M3d operator *(M3d x, M3d y)
		{
			var r = new M3d();
			for (int i = 0; i < 3; i++)
				for (int j = 0; j < 4; j++)
				{
					double s = x.a[i * 4] * y.a[j] + x.a[i * 4 + 1] * y.a[4 + j] + x.a[i * 4 + 2] * y.a[8 + j];
					if (j == 3)
						s += x.a[i * 4 + 3];
					r.a[i * 4 + j] = s;
				}
			return r;
		}
	}
}
