// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>One baked results animation (tools/result_convert PoseBake): joint world matrices and DObj visibility per frame.</summary>
	public sealed class MtraAnim
	{
		public string Name;
		public int Frames;
		public bool Loop;
		/// <summary>Frames x joints x 12 (3x4 row-major, p' = M [x y z 1]), the fighter's feet at the origin.</summary>
		public float[] World;
		public byte[] Visible;
		public int VisBytes;
		/// <summary>(frame, kind, a, b): 1 struct vis change, 2 sound effect a, 3 material animation, 4 model part animation,
		/// 5 pseudo-random sound effect (a or b).</summary>
		public readonly List<int[]> Events = new();
	}

	/// <summary>A victory-pose prop (ft_0BEC.c): an article MTBM drawn together with the posed fighter. The renderer
	/// skins it with W = RootXf x World[frame, j]; RootXf attaches it to a fighter joint (the RObj constraint: the
	/// joint's position and its scale-free rotation, the prop's own baked scale) or, for AttachJoint &lt; 0, pins it to
	/// the fighter's root with the facing yaw (the Dr. Mario pills' on_accessory). Baked by tools/result_convert.</summary>
	public sealed class MtraProp
	{
		public string Model;        // "<code>/Pl<code>_art<i>.mtbm" under the models dir
		public int AttachJoint;     // index into the baked anim's joints, -1 = pinned to the fighter's root
		public float Scl;
		public int Frames;
		public bool Loop;
		public int Joints;
		/// <summary>Frames x joints x 12 (3x4 row-major), relative to the prop's root.</summary>
		public float[] World;
	}

	/// <summary>The props of one winning variant (Win1/Win2/Win3), played for the whole pose, Wait loop included.</summary>
	public sealed class MtraPropSet
	{
		public string Name;
		public readonly List<MtraProp> Props = new();
	}

	/// <summary>
	/// The results poses of one fighter, converted from the user's own disc by tools/result_convert (MTRA v1, private, outside
	/// the mod). Terraria-free.
	/// </summary>
	public sealed class MtraFile
	{
		public const uint Magic = 0x4152544D;
		public const int Version = 1, HeaderSize = 128;

		public int Joints, DObjs, CharKind;
		public float ModelScale, NameTagHeight, ResultScale, Facing;
		public readonly float[] CamX0 = new float[8], CamX20 = new float[4], SlotOffX = new float[4], SlotOffY = new float[4];
		public readonly List<MtraAnim> Anims = new();
		public readonly List<MtraPropSet> PropSets = new();

		public MtraAnim Find(string name)
		{
			foreach (MtraAnim a in Anims)
				if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
					return a;
			return null;
		}

		/// <summary>Reads a file; null (and why) when it is missing or not a well-formed MTRA v1.</summary>
		public static MtraFile Load(string path, out string why)
		{
			why = null;
			try
			{
				if (!File.Exists(path))
				{
					why = "no file " + path;
					return null;
				}
				using var r = new BinaryReader(File.OpenRead(path));
				long len = r.BaseStream.Length;
				if (len < HeaderSize || r.ReadUInt32() != Magic || r.ReadInt32() != Version)
				{
					why = path + ": not an MTRA v1 file";
					return null;
				}
				var f = new MtraFile { Joints = r.ReadInt32(), DObjs = r.ReadInt32() };
				int n = r.ReadInt32();
				f.CharKind = r.ReadInt32();
				f.ModelScale = r.ReadSingle();
				f.NameTagHeight = r.ReadSingle();
				f.ResultScale = r.ReadSingle();
				f.Facing = r.ReadSingle();
				foreach (float[] t in new[] { f.CamX0, f.CamX20, f.SlotOffX, f.SlotOffY })
					for (int i = 0; i < t.Length; i++)
						t[i] = r.ReadSingle();
				r.ReadInt32();
				r.ReadInt32();
				if (f.Joints <= 0 || f.Joints > 512 || f.DObjs < 0 || f.DObjs > 4096 || n < 0 || n > 64)
				{
					why = $"{path}: bad counts ({f.Joints} joints, {f.DObjs} DObjs, {n} animations)";
					return null;
				}
				int visBytes = (f.DObjs + 7) / 8;
				for (int a = 0; a < n; a++)
				{
					string name = Encoding.ASCII.GetString(r.ReadBytes(16)).TrimEnd('\0');
					int frames = r.ReadInt32();
					bool loop = r.ReadInt32() != 0;
					int events = r.ReadInt32();
					r.ReadInt32();
					long need = (long)frames * f.Joints * 12 * 4 + (long)frames * visBytes + (long)events * 16;
					if (frames <= 0 || frames > 100000 || events < 0 || events > 100000 || r.BaseStream.Position + need > len)
					{
						why = $"{path}: animation {a} ({name}) is cut or has bad counts";
						return null;
					}
					var m = new MtraAnim { Name = name, Frames = frames, Loop = loop, VisBytes = visBytes, World = new float[frames * f.Joints * 12] };
					byte[] raw = r.ReadBytes(m.World.Length * 4);
					Buffer.BlockCopy(raw, 0, m.World, 0, raw.Length);
					m.Visible = r.ReadBytes(frames * visBytes);
					for (int e = 0; e < events; e++)
						m.Events.Add(new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32() });
					foreach (float v in m.World)
						if (!float.IsFinite(v))
						{
							why = $"{path}: animation {name} has a non-finite matrix";
							return null;
						}
					f.Anims.Add(m);
				}
				// optional victory-props tail (tools/result_convert): int n_sets, then per set name 16, int n_props,
				// then per prop model 32, attach joint, scl, frames, loop, joints, frames x joints x 12 f32.
				if (r.BaseStream.Position < len)
				{
					int sets = r.ReadInt32();
					if (sets < 0 || sets > 8)
					{
						why = $"{path}: bad prop set count {sets}";
						return null;
					}
					for (int s = 0; s < sets; s++)
					{
						string setName = Encoding.ASCII.GetString(r.ReadBytes(16)).TrimEnd('\0');
						int nProps = r.ReadInt32();
						if (nProps < 0 || nProps > 8)
						{
							why = $"{path}: bad prop count {nProps} in set {setName}";
							return null;
						}
						var ps = new MtraPropSet { Name = setName };
						for (int p = 0; p < nProps; p++)
						{
							string model = Encoding.ASCII.GetString(r.ReadBytes(32)).TrimEnd('\0');
							int attach = r.ReadInt32();
							float scl = r.ReadSingle();
							int frames = r.ReadInt32();
							bool loop = r.ReadInt32() != 0;
							int joints = r.ReadInt32();
							long need = (long)frames * joints * 12 * 4;
							if (frames <= 0 || frames > 100000 || joints <= 0 || joints > 512 || r.BaseStream.Position + need > len)
							{
								why = $"{path}: prop {p} of set {setName} is cut or has bad counts";
								return null;
							}
							var mp = new MtraProp { Model = model, AttachJoint = attach, Scl = scl, Frames = frames, Loop = loop, Joints = joints, World = new float[frames * joints * 12] };
							byte[] raw = r.ReadBytes(mp.World.Length * 4);
							Buffer.BlockCopy(raw, 0, mp.World, 0, raw.Length);
							foreach (float v in mp.World)
								if (!float.IsFinite(v))
								{
									why = $"{path}: prop {model} has a non-finite matrix";
									return null;
								}
							ps.Props.Add(mp);
						}
						f.PropSets.Add(ps);
					}
				}
				return f;
			}
			catch (Exception e)
			{
				why = $"{path}: {e.GetType().Name}: {e.Message}";
				return null;
			}
		}
	}

	/// <summary>
	/// One results player's demo fighter (gm_1798.c fn_8017A67C / Player_80036F34): variant 0..2 plays Win1..3 once and holds
	/// its final frame; the demo script keeps running. Variant 4 loops the loser's clap (Lose). Terraria-free.
	/// </summary>
	public sealed class PosePlayer
	{
		public MtraFile File { get; private set; }
		public int Variant { get; private set; }
		public MtraAnim Current { get; private set; }
		public MtraPropSet PropSet { get; private set; }
		public int Frame { get; private set; }
		private readonly List<int[]> _due = new();
		private int _scriptFrame;

		public bool Ready => File != null && Current != null;
		public static bool NeedsNeutralPose(int kind) => false;

		/// <summary>The props' own clock: they spawn with the pose and keep running through its Wait loop
		/// (an item's animation is independent of the fighter's), so all props of the set share the script frame.</summary>
		public int PropFrame(MtraProp p) => p.Loop ? Math.Max(0, _scriptFrame) % p.Frames : Math.Clamp(_scriptFrame, 0, p.Frames - 1);

		/// <summary>Demo fallback for unverified bakes: draw the model's intact bind pose, without animation or events.</summary>
		public void StartNeutral(MtraFile file)
		{
			Start(file, 4);
			if (Current == null) return;
			Current = new MtraAnim { Name = "Neutral", Frames = 1, Loop = true,
				World = Current.World, Visible = Current.Visible, VisBytes = Current.VisBytes };
		}

		public static string FirstAnim(int variant) => variant >= 0 && variant <= 2 ? "Win" + (variant + 1) : "Lose";

		public static string WaitAnim(int variant) => variant >= 0 && variant <= 2 ? "Win" + (variant + 1) + "Wait" : "Lose";

		public void Start(MtraFile file, int variant)
		{
			File = file;
			Variant = variant;
			Current = file?.Find(FirstAnim(variant)) ?? file?.Find(WaitAnim(variant)) ?? (file != null && file.Anims.Count > 0 ? file.Anims[0] : null);
			PropSet = variant >= 0 && variant <= 2 ? file?.PropSets.Find(s => string.Equals(s.Name, "Win" + (variant + 1), StringComparison.OrdinalIgnoreCase)) : null;
			Frame = 0;
			_scriptFrame = -1;
		}

		/// <summary>One frame. The events of the frame reached (sounds) are returned.</summary>
		public IReadOnlyList<int[]> Step()
		{
			_due.Clear();
			if (Current == null)
				return _due;
			// HSD starts at frame zero; a stopped AObj retains its endpoint. Its subaction timer is independent.
			_scriptFrame++;
			Frame = Current.Loop ? _scriptFrame % Current.Frames : Math.Min(_scriptFrame, Current.Frames - 1);
			foreach (int[] e in Current.Events)
				if (e[0] == _scriptFrame && (e[1] == 2 || e[1] == 5))
					_due.Add(e);
			return _due;
		}
	}

	/// <summary>
	/// The results scene's cameras (gm_1798.c), in the fighter's own space (its feet at the origin, the camera on +Z looking
	/// down -Z). Fov, aspect, near, far, eye z and the winner score table are read from results_camera.json
	/// (tools/result_convert, from the player's DOL). Per-fighter scale and slot offsets live in the baked .mtra.
	/// Instruction immediates that are not in that file (winner scale factor, interest offset, eye bumps, scissor,
	/// loser size by rank) are left out: the pose stays in frame at scale 1. The light rig is FighterLighting and is not
	/// loaded from here. Terraria-free apart from the path lookup.
	/// </summary>
	public static class ResultsCamera
	{
		public static float FovYDegrees => CamDisc.Fov;
        public static float Aspect => CamDisc.Aspect;
        public static float Near => CamDisc.Near;
        public static float Far => CamDisc.Far;

		/// <summary>gmResultScoreTableInit: the x shift of each winner's camera by the number of winners (fn_801795D4 / fn_801796F0).</summary>
        private static int[][] ScoreTable => CamDisc.Score;
        private static float[] LoserSize => CamDisc.LoserSize;

		/// <summary>The winner's model scale (fn_8017A67C: 1.8 x gmResultCharacterData.scale) and a loser's.</summary>
		public static float ModelScale(MtraFile f, int variant, int rank)
		{
			if (!CamDisc.Valid || f == null)
				return 1f;
			if (rank == 0)
				return CamDisc.WinnerFactor * f.ResultScale;
			int vi = Math.Clamp(variant, 0, 3);
			float nth = f.NameTagHeight > 1e-3f ? f.NameTagHeight : CamDisc.HeightOffset;
			return f.CamX20[vi] * LoserSize[Math.Clamp(rank, 0, 3)] * (CamDisc.WinnerStep / nth);
		}

		/// <summary>fn_8017A078: the camera of a winner (index among <paramref name="winners"/>) for the big shot.</summary>
		public static (Vector3 Eye, Vector3 Target) Winner(MtraFile f, int variant, int winners, int index)
		{
			if (!CamDisc.Valid) return (Vector3.UnitZ, Vector3.Zero);
            int mode = Math.Clamp(winners - 1, 0, 3);
			float val = ScoreTable[mode][Math.Clamp(index, 0, 3)];
			float y = CamDisc.HeightFactor * (f?.NameTagHeight ?? CamDisc.HeightOffset) - CamDisc.HeightOffset;
			float eyeZ = CamDisc.EyeZ + CamDisc.WinnerStep * (mode - 2) + CamDisc.WinnerDistance;
			if (mode == 0 && f != null)
			{
				if (f.CharKind == 5 && variant == 1) eyeZ += CamDisc.Bump;          // Bowser, Win2
				else if (f.CharKind == 9 && variant == 1) eyeZ += CamDisc.MarthBump;   // Marth, Win2
				else if (f.CharKind == 0 && variant == 2) eyeZ += CamDisc.Bump;     // Captain Falcon, Win3
			}
			// the model stands 100 in front of the interest point (its z is -100)
			return (new Vector3(-val, y, eyeZ + CamDisc.TargetZ), new Vector3(-val, y, CamDisc.TargetZ));
		}

		/// <summary>fn_8017A318: the camera of a player's panel (rank = is_big_loser).</summary>
		public static (Vector3 Eye, Vector3 Target) Panel(MtraFile f, int variant, int rank)
		{
			int vi = Math.Clamp(variant, 0, 3);
			if (!CamDisc.Valid) return (Vector3.UnitZ, Vector3.Zero);
            int r = Math.Clamp(rank, 0, 3);
			float x = 0f, y = 0f, z = CamDisc.EyeZ;
			if (f != null)
			{
				x = f.CamX0[vi] + f.SlotOffX[r];
				y = f.CamX0[4 + vi] + f.SlotOffY[r];
				float k = 1f - f.CamX20[vi];
				z += k < 0f ? CamDisc.PanelNegative * k : CamDisc.PanelPositive * k;
			}
			if (r == 0)
				z += CamDisc.PanelWinner;
			return (new Vector3(x, y, z + CamDisc.TargetZ), new Vector3(x, y, CamDisc.TargetZ));
		}

		/// <summary>The panel picture: gmResultCameraDesc's projection cut to the scissor (270..370, 124..276 of 640 x 480).</summary>
		public static Matrix PanelProjection()
		{
			if (!CamDisc.Valid || !(CamDisc.ScreenX > 0f) || !(CamDisc.ScreenY > 0f)) return Matrix.Identity;
            float top = Near * MathF.Tan(MathHelper.ToRadians(FovYDegrees) * 0.5f), right = top * Aspect;
			float l = right * (CamDisc.Scissor[0] / CamDisc.ScreenX - 1f), rr = right * (CamDisc.Scissor[1] / CamDisc.ScreenX - 1f);
			float t = top * (1f - CamDisc.Scissor[2] / CamDisc.ScreenY), b = top * (1f - CamDisc.Scissor[3] / CamDisc.ScreenY);
			return Matrix.CreatePerspectiveOffCenter(l, rr, b, t, Near, Far);
		}

		/// <summary>The big shot over a picture of <paramref name="aspect"/> (the game's fov kept vertically).</summary>
		public static Matrix FullProjection(float aspect)
			=> !CamDisc.Valid || !(aspect > 0f) ? Matrix.Identity : Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(FovYDegrees), aspect, Near, Far);
		static class CamDisc
		{
			public static readonly float Fov, Aspect, Near, Far, EyeZ;
			public static readonly int[][] Score = { new[] { 0, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 0, 0, 0, 0 } };
			public static readonly bool Valid;
            public static readonly float WinnerFactor, HeightFactor, HeightOffset, WinnerStep, WinnerDistance, Bump, MarthBump,
                PanelWinner, PanelNegative, PanelPositive, TargetZ, ScreenX, ScreenY;
            public static readonly float[] LoserSize = new float[4], Scissor = new float[4];

			static CamDisc()
			{
				if (!DiscData.TryJson("results", "results_camera.json", out JsonElement root))
					return;
				Fov = DiscData.Num(root, 0f, "fov");
				Aspect = DiscData.Num(root, 0f, "aspect");
				Near = DiscData.Num(root, 0f, "near");
				Far = DiscData.Num(root, 0f, "far");
				EyeZ = DiscData.Num(root, 0f, "eye_z");
                WinnerFactor = DiscData.Num(root, 0f, "winner_factor");
                HeightFactor = DiscData.Num(root, 0f, "height_factor");
                HeightOffset = DiscData.Num(root, 0f, "height_offset");
                WinnerStep = DiscData.Num(root, 0f, "winner_step");
                WinnerDistance = DiscData.Num(root, 0f, "winner_distance");
                Bump = DiscData.Num(root, 0f, "bump");
                MarthBump = DiscData.Num(root, 0f, "marth_bump");
                PanelWinner = DiscData.Num(root, 0f, "panel_winner");
                PanelNegative = DiscData.Num(root, 0f, "panel_negative");
                PanelPositive = DiscData.Num(root, 0f, "panel_positive");
                TargetZ = DiscData.Num(root, 0f, "target_z");
                ScreenX = DiscData.Num(root, 0f, "screen_center_x");
                ScreenY = DiscData.Num(root, 0f, "screen_center_y");
                float[] sizes = DiscData.Nums(root, "loser_size"), scissor = DiscData.Nums(root, "scissor");
                if (sizes?.Length == 4) Array.Copy(sizes, LoserSize, 4);
                if (scissor?.Length == 4) Array.Copy(scissor, Scissor, 4);
				if (root.TryGetProperty("score", out JsonElement s) && s.ValueKind == JsonValueKind.Array)
				{
					int row = 0;
					foreach (JsonElement line in s.EnumerateArray())
					{
						if (row >= 4 || line.ValueKind != JsonValueKind.Array)
							break;
						int c = 0;
						foreach (JsonElement e in line.EnumerateArray())
						{
							if (c >= 4)
								break;
							if (e.ValueKind != JsonValueKind.Number) continue;
                            if (e.TryGetInt32(out int i))
								Score[row][c] = i;
							else if (e.TryGetDouble(out double d) && d >= int.MinValue && d <= int.MaxValue)
								Score[row][c] = (int)d;
							c++;
						}
						row++;
					}
				}
				Valid = Fov > 0f && Fov < 180f && Aspect > 0f && Near > 0f && Far > Near
                    && Scissor[1] > Scissor[0] && Scissor[3] > Scissor[2] && HeightOffset > 0f;
                if (!Valid) DiscData.NoteMissing("results_camera.json");
			}
		}
	}

	/// <summary>
	/// Draws a fighter's .mtbm model (the same file and the same ModelPainter as the match's FighterRenderer) posed by a baked
	/// results frame, with Melee's light rig (ambient 0.45, key 0.75: FighterLighting's Melee mode), into a render target.
	/// Skinning as FighterRenderer.BuildSkin / Skin: S = W x IBM per joint (the bake's joint order is the .mtbm's), CPU, up
	/// to 8 influences. Terraria-free (the offline FNA harness runs it).
	/// </summary>
	public sealed class PoseRenderer : IDisposable
	{
		private readonly GraphicsDevice _gd;
		private readonly BasicEffect _fx;
		private ModelPaintContext _paint;
		private float[] _s = new float[12 * 64];
		private bool[] _vis = new bool[64];
		private readonly Dictionary<string, MtbmModel> _propModels = new();

		/// <summary>The MTBM models dir (EngineConfig.ModelsDir); prop models are "<code>/Pl<code>_art<i>.mtbm" under it.</summary>
		public string ModelsDir;

		public int LastMeshes, LastTris;

		public PoseRenderer(GraphicsDevice gd)
		{
			_gd = gd;
			_fx = new BasicEffect(gd) { LightingEnabled = true, PreferPerPixelLighting = false };
			Effect tev = null;
			try { tev = ModelTevShader.Create(gd); }
			catch (Exception) { tev = null; }
			_paint = ModelPaintContext.Create(gd, _fx, tev);
		}

		public void Dispose()
		{
			foreach (MtbmModel m in _propModels.Values)
				m?.Dispose();
			_propModels.Clear();
			_paint?.Dispose();
			_paint = null;
			_fx.Dispose();
		}

		/// <summary>Draws into <paramref name="rt"/> (cleared to transparent). False when the model and the bake do not match.</summary>
		public bool Draw(MtbmModel model, MtraFile file, MtraAnim anim, int frame, float scale, Vector3 eye, Vector3 target, Matrix projection, RenderTarget2D rt, PosePlayer player = null)
		{
			if (model == null || file == null || anim == null || rt == null)
				return false;
			if (model.JointCount != file.Joints) return false;
			int nj = model.JointCount;
			if (nj <= 0)
				return false;
			frame = Math.Clamp(frame, 0, anim.Frames - 1);
			int nmj = model.JointCount;
			if (_s.Length < nmj * 12) _s = new float[nmj * 12];
			if (_vis.Length < model.Meshes.Length) _vis = new bool[model.Meshes.Length];
			Array.Clear(_s, 0, nmj * 12);
			// S = W * IBM (FighterRenderer.BuildSkin)
			int wo = frame * file.Joints * 12;
			for (int j = 0; j < nj; j++)
			{
				if (anim.Name == "Neutral")
				{
					_s[j * 12] = _s[j * 12 + 5] = _s[j * 12 + 10] = 1f;
					continue;
				}
				float[] I = model.Ibm[j];
				int o = wo + j * 12, so = j * 12;
				for (int r = 0; r < 3; r++)
				{
					float w0 = anim.World[o + r * 4], w1 = anim.World[o + r * 4 + 1], w2 = anim.World[o + r * 4 + 2], w3 = anim.World[o + r * 4 + 3];
					for (int c = 0; c < 4; c++)
						_s[so + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
				}
			}
			int vo = frame * anim.VisBytes;
			for (int mi = 0; mi < model.Meshes.Length; mi++)
			{
				bool v = mi < file.DObjs && vo + mi / 8 < anim.Visible.Length && (anim.Visible[vo + mi / 8] & (1 << (mi % 8))) != 0;
				_vis[mi] = v && model.Meshes[mi].SkinMode != 2;
			}
			Skin(model);

			RenderTargetBinding[] saved = _gd.GetRenderTargets();
			try
			{
			_gd.SetRenderTarget(rt);
			_gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
			_fx.World = Matrix.CreateScale(scale);
			_fx.View = Matrix.CreateLookAt(eye, target, Vector3.Up);
			_fx.Projection = projection;
			// Melee's light rig (FighterLighting, Melee mode): ambient 0.45, key 0.75 from the upper left
			_fx.AmbientLightColor = new Vector3(0.45f);
			_fx.DirectionalLight0.Enabled = true;
			_fx.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(0.5f, -0.6f, -0.6f));
			_fx.DirectionalLight0.DiffuseColor = new Vector3(0.75f);
			_fx.DirectionalLight0.SpecularColor = Vector3.Zero;
			_fx.DirectionalLight1.Enabled = false;
			_fx.DirectionalLight2.Enabled = false;
			int meshes = 0, tris = 0;
			_gd.SamplerStates[0] = SamplerState.LinearClamp;
			ModelPainter.Draw(_paint, model, _vis, false, ref meshes, ref tris);
			ModelPainter.Draw(_paint, model, _vis, true, ref meshes, ref tris);
			if (player != null && player.PropSet != null && player.PropSet.Props.Count > 0 && anim.Name != "Neutral")
				DrawProps(file, anim, frame, player, ref meshes, ref tris);
			LastMeshes = meshes;
			LastTris = tris;
			return true;
			}
			finally { _gd.SetRenderTargets(saved); }
		}

		/// <summary>The victory props of the winning pose: each article MTBM skinned with S = W x IBM, W = RootXf x
		/// the prop's baked frame. RootXf mirrors the game's attach (an RObj pair copies the fighter part's position and its
		/// rotation with the fighter's scale stripped, robj.c resolveCnsOrientation; the item keeps its own scale) or, for a
		/// root-pinned prop, the facing yaw (itDrMarioPill_802C061C). Drawn with the fighter's World matrix, so the pose
		/// scale applies to the prop like the fighter.</summary>
		private void DrawProps(MtraFile file, MtraAnim anim, int frame, PosePlayer player, ref int meshes, ref int tris)
		{
			foreach (MtraProp p in player.PropSet.Props)
			{
				if (!_propModels.TryGetValue(p.Model, out MtbmModel pm))
				{
					try
					{
						string path = Path.Combine(ModelsDir ?? "", p.Model.Replace('/', Path.DirectorySeparatorChar));
						pm = !string.IsNullOrEmpty(ModelsDir) && File.Exists(path) ? MtbmModel.Load(path, _gd) : null;
					}
					catch (Exception)
					{
						pm = null;
					}
					_propModels[p.Model] = pm;
				}
				if (pm == null || pm.JointCount != p.Joints)
					continue;
				int pf = player.PropFrame(p);
				float[] root = RootXf(p, file, anim, frame);
				if (_s.Length < pm.JointCount * 12)
					_s = new float[pm.JointCount * 12];
				if (_vis.Length < pm.Meshes.Length)
					_vis = new bool[pm.Meshes.Length];
				Array.Clear(_s, 0, pm.JointCount * 12);
				int wo = pf * p.Joints * 12;
				var w = new float[12];
				for (int j = 0; j < pm.JointCount; j++)
				{
					float[] I = pm.Ibm[j];
					int o = wo + j * 12, so = j * 12;
					// W = RootXf x PropWorld (both 3x4 row-major)
					for (int r = 0; r < 3; r++)
					{
						float a0 = root[r * 4], a1 = root[r * 4 + 1], a2 = root[r * 4 + 2], a3 = root[r * 4 + 3];
						for (int c = 0; c < 4; c++)
							w[r * 4 + c] = a0 * p.World[o + c] + a1 * p.World[o + 4 + c] + a2 * p.World[o + 8 + c] + (c == 3 ? a3 : 0f);
					}
					// S = W x IBM
					for (int r = 0; r < 3; r++)
					{
						float w0 = w[r * 4], w1 = w[r * 4 + 1], w2 = w[r * 4 + 2], w3 = w[r * 4 + 3];
						for (int c = 0; c < 4; c++)
							_s[so + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
					}
				}
				for (int mi = 0; mi < pm.Meshes.Length; mi++)
					_vis[mi] = pm.Meshes[mi].SkinMode != 2;   // a picked-up item has every DObj visible
				Skin(pm);
				ModelPainter.Draw(_paint, pm, _vis, false, ref meshes, ref tris);
				ModelPainter.Draw(_paint, pm, _vis, true, ref meshes, ref tris);
			}
		}

		/// <summary>The prop root's world matrix (3x4 row-major, in the bake's units): attached = the fighter joint's
		/// position and scale-free rotation times the baked scale; pinned = the facing yaw times the baked scale
		/// (the fighter stands at the origin in this space, so a pinned prop needs no translation).</summary>
		private static float[] RootXf(MtraProp p, MtraFile file, MtraAnim anim, int frame)
		{
			var m = new float[12];
			if (p.AttachJoint >= 0 && p.AttachJoint < file.Joints)
			{
				int o = (frame * file.Joints + p.AttachJoint) * 12;
				// strip the fighter's scale from the rotation columns (resolveCnsOrientation normalizes them)
				for (int c = 0; c < 3; c++)
				{
					float x = anim.World[o + c], y = anim.World[o + 4 + c], z = anim.World[o + 8 + c];
					float l = MathF.Sqrt(x * x + y * y + z * z);
					float k = l > 1e-12f ? p.Scl / l : 0f;
					m[c] = x * k; m[4 + c] = y * k; m[8 + c] = z * k;
				}
				m[3] = anim.World[o + 3]; m[7] = anim.World[o + 7]; m[11] = anim.World[o + 11];
			}
			else
			{
				float ry = MathF.PI * 0.5f * (file?.Facing ?? 0f);
				float c = MathF.Cos(ry), s = MathF.Sin(ry), k = p.Scl;
				m[0] = c * k; m[2] = s * k; m[5] = k; m[8] = -s * k; m[10] = c * k;
			}
			return m;
		}

		/// <summary>FighterRenderer.Skin: v = sum w S[j] v_bind, up to 8 influences.</summary>
		private void Skin(MtbmModel model)
		{
			int nmj = model.JointCount;
			float[] S = _s;
			for (int mi = 0; mi < model.Meshes.Length; mi++)
			{
				if (!_vis[mi]) continue;
				MtbmMesh me = model.Meshes[mi];
				float[] P = me.Pos, N = me.Nrm, W = me.Weights;
				byte[] J = me.Joints;
				VertexPNCT[] o = me.Skinned;
				for (int v = 0; v < me.VertexCount; v++)
				{
					float x = P[v * 3], y = P[v * 3 + 1], z = P[v * 3 + 2], nx = N[v * 3], ny = N[v * 3 + 1], nz = N[v * 3 + 2];
					float rx = 0, ry = 0, rz = 0, qx = 0, qy = 0, qz = 0;
					for (int k = 0; k < 8; k++)
					{
						float w = W[v * 8 + k];
						if (w == 0f) continue;
						int j = J[v * 8 + k];
						if (j >= nmj) continue;
						int b = j * 12;
						rx += w * (S[b] * x + S[b + 1] * y + S[b + 2] * z + S[b + 3]);
						ry += w * (S[b + 4] * x + S[b + 5] * y + S[b + 6] * z + S[b + 7]);
						rz += w * (S[b + 8] * x + S[b + 9] * y + S[b + 10] * z + S[b + 11]);
						qx += w * (S[b] * nx + S[b + 1] * ny + S[b + 2] * nz);
						qy += w * (S[b + 4] * nx + S[b + 5] * ny + S[b + 6] * nz);
						qz += w * (S[b + 8] * nx + S[b + 9] * ny + S[b + 10] * nz);
					}
					o[v].Position = new Vector3(rx, ry, rz);
					float ln = MathF.Sqrt(qx * qx + qy * qy + qz * qz);
					o[v].Normal = ln > 1e-12f ? new Vector3(qx / ln, qy / ln, qz / ln) : Vector3.UnitZ;
				}
			}
		}
	}
}
