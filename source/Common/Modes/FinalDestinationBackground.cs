// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// Final Destination's background, the pure part (Terraria-free; docs/TERRASMASH_MODES.md, "Entorno de los modos
	/// originales"). Melee's stage code (decomp src/melee/gr/grlast.c) runs a 17-phase machine: grLast_8021B920 enters a
	/// phase, grLast_8021B2E8 counts its frames and grLast_8021B5C4 picks the next one. A "hold" phase ends when its counter
	/// passes 1800 frames (the check runs before the increment, so 1801 frames); a "transition" phase ends when the
	/// animations it started reach their end, whose lengths are read from the user's own GrNLa.dat (map groups 4-9). This
	/// class keeps that schedule and paints each phase with the CLOSEST VANILLA TERRARIA art (textures loaded at run time
	/// from the user's install, nothing of Melee): the composer emits plain draw operations that FinalDestinationSky
	/// draws in game and that tools render offline.
	/// </summary>
	public static class FdSchedule
	{
		/// <summary>Frames of a hold phase: grLast_8021B2E8 sets the advance flag once xC8 &gt; 1800, before xC8 += 1.</summary>
		public const int Hold = 1801;

		/// <summary>What the screen shows (the vanilla analogue of each Melee scene; the GrNLa.dat map group in brackets).</summary>
		public enum Scene
		{
			/// <summary>[group 4: Milky Way, stars, star dust] deep space nebula: the Stardust sky's gradient, a Perlin nebula band, vanilla stars.</summary>
			Space,
			/// <summary>[group 5: thin lines + Greek-key bands] black and teal: the Vortex sky's gradient, green circuit lines and bolts, key bands.</summary>
			Lines,
			/// <summary>[group 6: blue-grey wall panels + Greek key] a navy corridor: the glowing mushroom far background, panel columns, key bands.</summary>
			Corridor,
			/// <summary>[group 7: speed streaks + Milky Way, rocking] warp: Stardust gradient, Nebula sky beams turning around the centre.</summary>
			Warp,
			/// <summary>[group 8: ground seen from above + clouds; fog AACAFF] high above the world: the day sky, far mountains, clouds.</summary>
			Sky,
			/// <summary>[group 9: water ripples + sparkles; random dark fog] the Aether look: stars, shimmering Perlin caustics, sparkles.</summary>
			Aether,
		}

		/// <summary>One phase of grLast's machine.</summary>
		public readonly struct Phase
		{
			public readonly int Number, Frames;
			public readonly string Why;

			public Phase(int number, int frames, string why)
			{
				Number = number;
				Frames = frames;
				Why = why;
			}
		}

		/// <summary>
		/// The phases in order. Transition lengths: the longest animation each phase starts on map groups 4-8 (GrNLa.dat joint
		/// animation end frames, all ANIM_LOOP: anim 1 = 100/200/100/100/100, anim 3 = 500/100/100/100/100, anim 5 =
		/// 100/100/200/200/200, anim 7 = 100/700/700/700/700, anim 9 = 150 x5). Phases 9, 10, 13, 14, 16 and 17 also wait for
		/// a looping part-2 animation or a material animation whose end the decomp does not fix: their extra frames are
		/// estimates (marked "est."), at most about one second each.
		/// </summary>
		public static readonly Phase[] Phases =
		{
			new(1, Hold, "space: hold (anim 0, fog dark purple 0C0628 lights)"),
			new(2, 200, "transition: anim 1 on groups 4-8, longest 200 (group 5)"),
			new(3, 1, "anim 2 is set and replaced the next frame (case 3 -> 4 at once)"),
			new(4, 500, "transition: anim 3, longest 500 (group 4: the Milky Way leaves)"),
			new(5, Hold, "lines: hold (anim 4)"),
			new(6, 200, "transition: anim 5, longest 200 (groups 6-8)"),
			new(7, Hold, "corridor: hold (anim 6)"),
			new(8, 700, "transition: anim 7, longest 700 (groups 5-8)"),
			new(9, Hold + 50, "warp: hold + wait for group 7 part 2 frame >= 100 (0..99, est. 50); rocking ramps in over 180"),
			new(10, 30, "fog -> AACAFF over 120, camera quake; until group 7 part 2 ends (est. 30); rocking ramps out (1/58 per frame)"),
			new(11, 150, "transition: anim 9 = 150 on every group, camera quake"),
			new(12, Hold, "sky: hold (anim 10)"),
			new(13, 120, "fog -> C8C8C8 over 120 + material x0 (est. = the fog fade)"),
			new(14, 60, "fog -> black over 60, groups 4-8 removed, group 9 created (est. = the fog fade)"),
			new(15, Hold, "ripples: hold, random dark fog colours (components 0 or 0x1E) fading 60..119 frames each"),
			new(16, 60, "fog -> black over 60 + material x8 (est. = the fog fade)"),
			new(17, 60, "groups 4-8 created again + material xC (est. 60)"),
		};

		private static readonly int[] Starts = BuildStarts();

		/// <summary>Frames of one full cycle (phase 1 again after phase 17).</summary>
		public static readonly int CycleFrames = Starts[Phases.Length];

		private static int[] BuildStarts()
		{
			var s = new int[Phases.Length + 1];
			for (int i = 0; i < Phases.Length; i++)
				s[i + 1] = s[i] + Phases[i].Frames;
			return s;
		}

		/// <summary>The first frame (from GO) of phase n (1..17) in the first cycle.</summary>
		public static int StartOf(int phaseNumber) => Starts[Math.Clamp(phaseNumber, 1, Phases.Length) - 1];

		/// <summary>The phase (1..17) and the frame inside it, for a match frame (from GO; negative = before GO = phase 1 frame 0).</summary>
		public static (int Phase, int Local, int Cycle) At(long frame)
		{
			if (frame < 0)
				return (1, 0, 0);
			int cycle = (int)(frame / CycleFrames);
			int f = (int)(frame % CycleFrames);
			for (int i = 0; i < Phases.Length; i++)
				if (f < Starts[i + 1])
					return (Phases[i].Number, f - Starts[i], cycle);
			return (1, 0, cycle + 1);
		}

		public static float Smooth(float x)
		{
			x = Math.Clamp(x, 0f, 1f);
			return x * x * (3f - 2f * x);
		}

		/// <summary>What the background looks like at one frame.</summary>
		public struct Look
		{
			public Scene A, B;
			/// <summary>How much of scene B is over scene A (0 = only A).</summary>
			public float Mix;
			/// <summary>A colour over everything (Melee's fog / clear colour fades), premultiplied alpha.</summary>
			public float OverR, OverG, OverB, OverA;
			/// <summary>Greek-key band strength over the scenes (the transition out of space).</summary>
			public float ExtraBands;
			/// <summary>Warp rocking 0..1 (grLast u.last.xDC).</summary>
			public float Spin;
			/// <summary>Background shake in pixels at 1080p (Camera_RequestQuake loop in phases 10-11).</summary>
			public float Quake;
			/// <summary>The ripples' fog colour (0..1 per component; Melee: 0 or 30/255).</summary>
			public float TintR, TintG, TintB;
			public int Phase, Local;
		}

		/// <summary>The look at a match frame. seed varies the ripples' colour sequence (Melee: HSD_Randi).</summary>
		public static Look LookAt(long frame, int seed)
		{
			var (phase, local, cycle) = At(frame);
			var k = new Look { Phase = phase, Local = local, A = Scene.Space, B = Scene.Space };
			int start2 = StartOf(2), f = (int)(frame < 0 ? 0 : frame % CycleFrames);
			switch (phase)
			{
				case 1:
					k.A = Scene.Space;
					break;
				case 2:
				case 3:
				case 4:
				{
					// The Milky Way leaves while the lines and the key bands come in (video: first streak at 07:29.9 = 30.0 s
					// after GO, black with lines by 07:24 = ~360 frames in).
					float x = (f - start2) / 360f;
					k.A = Scene.Space;
					k.B = Scene.Lines;
					k.Mix = Smooth(x);
					k.ExtraBands = (float)Math.Sin(Math.PI * Math.Clamp(x, 0f, 1f)) * 0.9f;
					break;
				}
				case 5:
					k.A = Scene.Lines;
					break;
				case 6:
					k.A = Scene.Lines;
					k.B = Scene.Corridor;
					k.Mix = Smooth(local / 200f);
					break;
				case 7:
					k.A = Scene.Corridor;
					break;
				case 8:
					k.A = Scene.Corridor;
					k.B = Scene.Warp;
					k.Mix = Smooth(local / 700f);
					break;
				case 9:
					k.A = Scene.Warp;
					k.Spin = Math.Clamp(local / 180f, 0f, 1f);
					break;
				case 10:
				case 11:
				{
					int l = phase == 10 ? local : Phases[9].Frames + local;      // frames since phase 10 started
					k.A = Scene.Warp;
					k.B = Scene.Sky;
					k.Mix = phase == 10 ? 0f : Smooth(local / 150f);
					k.Spin = Math.Clamp(1f - l / 58f, 0f, 1f);
					k.Quake = 3f;
					// fog to light blue over 120 frames; it is the sky's own colour, so it fades back out as the sky arrives
					float flash = Smooth(l / 120f) * (1f - Smooth((l - 60f) / 120f));
					SetOver(ref k, 0xAA / 255f, 0xCA / 255f, 0xFF / 255f, flash * 0.85f);
					break;
				}
				case 12:
					k.A = Scene.Sky;
					break;
				case 13:
					k.A = Scene.Sky;
					SetOver(ref k, 0xC8 / 255f, 0xC8 / 255f, 0xC8 / 255f, Smooth(local / 120f));
					break;
				case 14:
				{
					k.A = Scene.Sky;
					k.B = Scene.Aether;
					k.Mix = local >= Phases[13].Frames - 1 ? 1f : 0f;
					float t = Smooth(local / 60f);
					SetOver(ref k, 0xC8 / 255f * (1f - t), 0xC8 / 255f * (1f - t), 0xC8 / 255f * (1f - t), 1f);
					break;
				}
				case 15:
				{
					k.A = Scene.Aether;
					(k.TintR, k.TintG, k.TintB) = RippleTint(local, seed + cycle * 7919);
					SetOver(ref k, 0f, 0f, 0f, 1f - Smooth(local / 90f));
					break;
				}
				case 16:
					k.A = Scene.Aether;
					(k.TintR, k.TintG, k.TintB) = RippleTint(Phases[14].Frames, seed + cycle * 7919);
					SetOver(ref k, 0f, 0f, 0f, Smooth(local / 60f));
					break;
				case 17:
					k.A = Scene.Space;
					SetOver(ref k, 0f, 0f, 0f, 1f - Smooth(local / 60f));
					break;
			}
			return k;
		}

		private static void SetOver(ref Look k, float r, float g, float b, float a)
		{
			k.OverA = Math.Clamp(a, 0f, 1f);
			k.OverR = r * k.OverA;
			k.OverG = g * k.OverA;
			k.OverB = b * k.OverA;
		}

		/// <summary>
		/// Phase 15's fog: grLast_8021B2E8 case 15 picks r, g, b each 0 or 0x1E (never all 0x1E, never the colour in place)
		/// and fades to it over 60 + Randi(60) frames (grLast_8021C40C / grLast_8021C500, a linear step each frame); when
		/// the fade ends it picks again. Replayed from the phase start with a deterministic generator.
		/// </summary>
		public static (float R, float G, float B) RippleTint(int local, int seed)
		{
			var rng = new Rng(seed);
			float r = 0f, g = 0f, b = 0f;   // phase 14 left the fog black
			int t = 0;
			while (true)
			{
				float nr, ng, nb;
				do
				{
					nr = rng.Next(2) * 30f / 255f;
					ng = rng.Next(2) * 30f / 255f;
					nb = rng.Next(2) * 30f / 255f;
				} while ((nr > 0 && ng > 0 && nb > 0) || (nr == r && ng == g && nb == b));
				int len = 60 + rng.Next(60);
				if (local < t + len)
				{
					float x = (local - t + 1) / (float)len;
					return (r + (nr - r) * x, g + (ng - g) * x, b + (nb - b) * x);
				}
				t += len;
				r = nr;
				g = ng;
				b = nb;
			}
		}

		/// <summary>The light the Terraria tiles get from this sky (0..1): the Final Destination platform stays readable,
		/// as Melee lights its stage on its own; the sky phases are full daylight.</summary>
		public static (float R, float G, float B) TileLight(in Look k)
		{
			(float r, float g, float b) L(Scene s) => s switch
			{
				Scene.Sky => (1f, 1f, 1f),
				Scene.Corridor => (0.78f, 0.84f, 0.92f),
				Scene.Lines => (0.76f, 0.86f, 0.84f),
				Scene.Aether => (0.80f, 0.82f, 0.92f),
				_ => (0.80f, 0.78f, 0.92f),
			};
			var a = L(k.A);
			var b = L(k.B);
			return (a.r + (b.r - a.r) * k.Mix, a.g + (b.g - a.g) * k.Mix, a.b + (b.b - a.b) * k.Mix);
		}

		/// <summary>A small deterministic generator (xorshift32), the same in game and offline.</summary>
		public struct Rng
		{
			private uint _s;

			public Rng(int seed) => _s = (uint)seed * 2654435761u + 0x9E3779B9u | 1u;

			public uint NextU()
			{
				_s ^= _s << 13;
				_s ^= _s >> 17;
				_s ^= _s << 5;
				return _s;
			}

			public int Next(int n) => (int)(NextU() % (uint)n);

			public float NextF() => (NextU() & 0xFFFFFF) / 16777216f;
		}
	}

	/// <summary>The vanilla textures the background uses (paths in Terraria's content, loaded from the user's install).</summary>
	public enum FdTex
	{
		Pixel,
		StardustGradient,
		VortexGradient,
		NebulaBeam,
		VortexBolt,
		Perlin,
		Star0,
		Star1,
		Star2,
		Star3,
		Star4,
		StardustStar,
		DaySky,
		FarMountains,
		MushroomFar,
		Cloud0,
		Cloud5,
		Cloud10,
		Count,
	}

	public static class FdTextures
	{
		/// <summary>The content path of each texture (Terraria's "Images/..." asset names).</summary>
		public static string PathOf(FdTex t) => t switch
		{
			FdTex.Pixel => "Images/MagicPixel",
			FdTex.StardustGradient => "Images/Misc/StarDustSky/Background",
			FdTex.VortexGradient => "Images/Misc/VortexSky/Background",
			FdTex.NebulaBeam => "Images/Misc/NebulaSky/Beam",
			FdTex.VortexBolt => "Images/Misc/VortexSky/Bolt",
			FdTex.Perlin => "Images/Misc/Perlin",
			FdTex.Star0 => "Images/Star_0",
			FdTex.Star1 => "Images/Star_1",
			FdTex.Star2 => "Images/Star_2",
			FdTex.Star3 => "Images/Star_3",
			FdTex.Star4 => "Images/Star_4",
			FdTex.StardustStar => "Images/Misc/StarDustSky/Star 0",
			FdTex.DaySky => "Images/Background_0",
			FdTex.FarMountains => "Images/Background_7",
			FdTex.MushroomFar => "Images/Background_321",
			FdTex.Cloud0 => "Images/Cloud_0",
			FdTex.Cloud5 => "Images/Cloud_5",
			FdTex.Cloud10 => "Images/Cloud_10",
			_ => null,
		};
	}

	/// <summary>One sprite of the background: where, which part of the texture, which colour (premultiplied), how.</summary>
	public struct SkyOp
	{
		public FdTex Tex;
		public float X, Y, W, H;
		/// <summary>Source rectangle in texels; W &lt;= 0 = the whole texture.</summary>
		public float SrcX, SrcY, SrcW, SrcH;
		public float R, G, B, A;
		/// <summary>Rotation in radians around (X, Y) = the origin point of the destination (OriginX, OriginY in 0..1 of the size).</summary>
		public float Rotation, OriginX, OriginY;
		public bool Additive;
	}

	/// <summary>Turns a <see cref="FdSchedule.Look"/> into draw operations for a screen of w x h pixels.</summary>
	public static class FdComposer
	{
		/// <summary>The draw list of one frame. size gives each texture's size in texels (game: the loaded asset; offline: the decoded file).</summary>
		public static void Compose(long frame, int seed, int w, int h, Func<FdTex, (int W, int H)> size, List<SkyOp> ops)
		{
			ops.Clear();
			var look = FdSchedule.LookAt(frame, seed);
			float t = frame < 0 ? 0f : frame;
			float qx = 0f, qy = 0f;
			if (look.Quake > 0f)
			{
				var q = new FdSchedule.Rng((int)(frame * 31 + 7));
				float s = look.Quake * h / 1080f;
				qx = (q.NextF() * 2f - 1f) * s;
				qy = (q.NextF() * 2f - 1f) * s;
			}
			var c = new Ctx { Ops = ops, W = w, H = h, Size = size, T = t, Qx = qx, Qy = qy, Seed = seed, Look = look };
			// opaque base: a scene never lets the vanilla sky (sun, moon, clouds, mountains) show through
			c.Rect(FdTex.Pixel, -8, -8, w + 16, h + 16, 0f, 0f, 0f, 1f, noQuake: true);
			float wa = 1f - look.Mix, wb = look.Mix;
			if (look.A == look.B)
				DrawScene(c, look.A, 1f);
			else
			{
				if (wa > 0.001f)
					DrawScene(c, look.A, wa);
				if (wb > 0.001f)
					DrawScene(c, look.B, wb);
			}
			if (look.ExtraBands > 0.001f)
				Bands(c, look.ExtraBands, 0.55f, 0.85f, 0.80f, horizontalScroll: false);
			if (look.OverA > 0.001f)
				c.Rect(FdTex.Pixel, -4, -4, w + 8, h + 8, look.OverR, look.OverG, look.OverB, look.OverA, noQuake: true);
		}

		private sealed class Ctx
		{
			public List<SkyOp> Ops;
			public int W, H;
			public Func<FdTex, (int W, int H)> Size;
			public float T, Qx, Qy;
			public int Seed;
			public FdSchedule.Look Look;

			/// <summary>The scale of 1080p art to this screen.</summary>
			public float S => H / 1080f;

			public void Rect(FdTex tex, float x, float y, float w, float h, float r, float g, float b, float a, bool additive = false, bool noQuake = false)
			{
				Ops.Add(new SkyOp
				{
					Tex = tex, X = x + (noQuake ? 0 : Qx), Y = y + (noQuake ? 0 : Qy), W = w, H = h, R = r * a, G = g * a, B = b * a,
					A = additive ? 0f : a, Additive = additive,
				});
			}

			public void Sprite(FdTex tex, float cx, float cy, float w, float h, float rot, float r, float g, float b, float a, bool additive,
			                   float ox = 0.5f, float oy = 0.5f, float sx = 0, float sy = 0, float sw = 0, float sh = 0)
			{
				Ops.Add(new SkyOp
				{
					Tex = tex, X = cx + Qx, Y = cy + Qy, W = w, H = h, Rotation = rot, OriginX = ox, OriginY = oy,
					SrcX = sx, SrcY = sy, SrcW = sw, SrcH = sh, R = r * a, G = g * a, B = b * a, A = additive ? 0f : a, Additive = additive,
				});
			}
		}

		private static void DrawScene(Ctx c, FdSchedule.Scene s, float a)
		{
			switch (s)
			{
				case FdSchedule.Scene.Space: Space(c, a); break;
				case FdSchedule.Scene.Lines: Lines(c, a); break;
				case FdSchedule.Scene.Corridor: Corridor(c, a); break;
				case FdSchedule.Scene.Warp: Warp(c, a); break;
				case FdSchedule.Scene.Sky: Sky(c, a); break;
				case FdSchedule.Scene.Aether: Aether(c, a); break;
			}
		}

		// ------------------------------------------------------------------ scenes

		/// <summary>Deep space (Melee: the Milky Way band over dark blue-purple, stars): the Stardust sky's gradient, a
		/// Perlin nebula band across the screen, vanilla stars that twinkle.</summary>
		private static void Space(Ctx c, float a)
		{
			c.Rect(FdTex.StardustGradient, 0, -c.H * 0.35f, c.W, c.H * 1.6f, 0.24f, 0.22f, 0.46f, a);
			Nebula(c, a * 0.75f, 0.40f, 0.26f, 0.85f, -0.32f, 0.47f);
			Nebula(c, a * 0.55f, 0.18f, 0.26f, 0.75f, -0.27f, 0.53f, phase: 1.7f);
			Stars(c, a, 170, 1.0f);
			Sparkles(c, a, 6, 0.9f, 0.85f, 1f);
		}

		/// <summary>A Perlin band (additive) rotated across the screen, drifting slowly.</summary>
		private static void Nebula(Ctx c, float a, float r, float g, float b, float angle, float yFrac, float phase = 0f)
		{
			var (pw, ph) = c.Size(FdTex.Perlin);
			if (pw <= 0)
				return;
			float len = c.W * 1.9f, thick = c.H * 0.46f;
			float drift = c.T * 0.08f + phase * 100f;
			SoftBand(c, c.W * 0.5f, c.H * yFrac, len, thick, angle, r, g, b, a * 0.9f,
			         PingPong(drift, pw * 0.1f), ph * 0.25f, pw * 0.9f, ph * 0.35f);
			SoftBand(c, c.W * 0.5f, c.H * yFrac, len * 0.95f, thick * 0.4f, angle, r * 1.4f + 0.15f, g * 1.4f + 0.15f, b * 1.1f, a * 0.55f,
			         PingPong(drift * 1.7f, pw * 0.4f), ph * 0.6f, pw * 0.6f, ph * 0.2f);
		}

		/// <summary>
		/// A band of the Perlin texture with soft edges: the band is cut across its thickness into strips whose strength
		/// follows a bell curve (additive), each strip taking its own slice of the source so the noise stays continuous.
		/// </summary>
		private static void SoftBand(Ctx c, float cx, float cy, float len, float thick, float angle, float r, float g, float b, float a,
		                             float sx, float sy, float sw, float sh)
		{
			const int N = 13;
			float nx = -(float)Math.Sin(angle), ny = (float)Math.Cos(angle);
			for (int i = 0; i < N; i++)
			{
				float u = (i + 0.5f) / N * 2f - 1f;                 // -1..1 across the band
				float bell = (float)Math.Exp(-u * u * 2.6f);
				float d = u * thick * 0.5f;
				// the strip's source is centred on the same band row as its place on screen: neighbours overlap seamlessly
				float srcStart = Math.Max(0f, sy + sh * (i + 0.5f) / N - sh / N * 0.85f);
				c.Sprite(FdTex.Perlin, cx + nx * d, cy + ny * d, len, thick / N * 1.7f, angle, r, g, b, a * bell * 0.8f, additive: true,
				         sx: sx, sy: srcStart, sw: sw, sh: sh / N * 1.7f);
			}
		}

		/// <summary>A fixed star field (positions from the seed) using vanilla Star_0..Star_4, twinkling.</summary>
		private static void Stars(Ctx c, float a, int count, float bright)
		{
			var rng = new FdSchedule.Rng(c.Seed * 13 + 101);
			for (int i = 0; i < count; i++)
			{
				float x = rng.NextF() * c.W, y = rng.NextF() * c.H;
				int kind = rng.Next(5);
				float tw = 0.55f + 0.45f * (float)Math.Sin(c.T * (0.02f + rng.NextF() * 0.05f) + rng.NextF() * 6.28f);
				FdTex tex = kind switch { 0 => FdTex.Star0, 1 => FdTex.Star1, 2 => FdTex.Star2, 3 => FdTex.Star3, _ => FdTex.Star4 };
				var (tw0, th0) = c.Size(tex);
				float sc = (kind < 2 ? 1.6f : 2.0f) * c.S * (0.6f + rng.NextF() * 0.6f);
				c.Sprite(tex, x, y, Math.Max(1f, tw0 * sc), Math.Max(1f, th0 * sc), 0f, 1f, 1f, 1f, a * tw * bright, additive: true);
			}
		}

		/// <summary>A few bright four-point sparkles (the Stardust sky's star).</summary>
		private static void Sparkles(Ctx c, float a, int count, float r, float g, float b)
		{
			var rng = new FdSchedule.Rng(c.Seed * 7 + 55);
			for (int i = 0; i < count; i++)
			{
				float x = rng.NextF() * c.W, y = rng.NextF() * c.H * 0.8f;
				float pulse = 0.5f + 0.5f * (float)Math.Sin(c.T * 0.04f + i * 1.9f);
				float sz = (40f + 50f * rng.NextF()) * c.S * (0.7f + 0.3f * pulse);
				c.Sprite(FdTex.StardustStar, x, y, sz, sz, 0f, r, g, b, a * (0.4f + 0.6f * pulse), additive: true);
			}
		}

		/// <summary>The lines (Melee: thin lines in the dark and Greek-key bands sweeping): the Vortex sky's dark teal gradient,
		/// green orthogonal circuit lines that grow out of the centre, a vanilla Vortex bolt now and then, key bands.</summary>
		private static void Lines(Ctx c, float a)
		{
			c.Rect(FdTex.VortexGradient, 0, -c.H * 0.2f, c.W, c.H * 1.4f, 0.06f, 0.14f, 0.12f, a);
			Circuit(c, a, 0.25f, 0.75f, 0.45f, 26, 0.35f);
			// a vanilla bolt every few seconds at a pseudo-random place
			int slot = (int)(c.T / 150f);
			var rng = new FdSchedule.Rng(c.Seed + slot * 977);
			float local = c.T - slot * 150f;
			if (local < 18f)
			{
				var (bw, bh) = c.Size(FdTex.VortexBolt);
				float sc = c.S * (0.35f + rng.NextF() * 0.3f);
				c.Sprite(FdTex.VortexBolt, rng.NextF() * c.W, rng.NextF() * c.H * 0.6f, bw * sc, bh * sc, rng.NextF() * 0.6f - 0.3f,
				         0.5f, 1f, 0.7f, a * (1f - local / 18f) * 0.8f, additive: true, oy: 0.1f);
			}
			Bands(c, a, 0.35f, 0.80f, 0.70f, horizontalScroll: false);
		}

		/// <summary>Orthogonal line segments in rings around the centre that grow outwards and fade (flying through).</summary>
		private static void Circuit(Ctx c, float a, float r, float g, float b, int perRing, float speed)
		{
			const int Rings = 5;
			float cx = c.W * 0.5f, cy = c.H * 0.45f;
			for (int ring = 0; ring < Rings; ring++)
			{
				float age = ((c.T * speed / 60f) + ring / (float)Rings) % 1f;     // 0 = far (centre), 1 = passed
				float scale = 0.15f + age * age * 2.2f;
				float fade = Smooth01(age * 4f) * (1f - Smooth01((age - 0.75f) * 4f));
				var rng = new FdSchedule.Rng(c.Seed * 31 + ring * 7 + (int)((c.T * speed / 60f) + ring / (float)Rings) * 101);
				float th = Math.Max(1f, 2f * c.S * (0.5f + age));
				for (int i = 0; i < perRing; i++)
				{
					float px = (rng.NextF() * 2f - 1f) * c.W * 0.6f, py = (rng.NextF() * 2f - 1f) * c.H * 0.6f;
					float len = (60f + rng.NextF() * 260f) * c.S;
					bool horizontal = rng.Next(2) == 0;
					float x = cx + px * scale, y = cy + py * scale, l = len * scale;
					if (horizontal)
						c.Rect(FdTex.Pixel, x, y, l, th, r, g, b, a * fade * 0.8f, additive: true);
					else
						c.Rect(FdTex.Pixel, x, y, th, l, r, g, b, a * fade * 0.8f, additive: true);
					// an elbow: lines in Melee turn corners
					if (rng.Next(3) == 0)
					{
						float l2 = (40f + rng.NextF() * 160f) * c.S * scale;
						if (horizontal)
							c.Rect(FdTex.Pixel, x + l - th, y, th, l2, r, g, b, a * fade * 0.8f, additive: true);
						else
							c.Rect(FdTex.Pixel, x, y + l - th, l2, th, r, g, b, a * fade * 0.8f, additive: true);
					}
				}
			}
		}

		private static float Smooth01(float x) => FdSchedule.Smooth(x);

		/// <summary>A value going 0 -> max -> 0 (a source rectangle that slides inside its texture and never leaves it).</summary>
		public static float PingPong(float v, float max)
		{
			if (max <= 0f)
				return 0f;
			float p = v % (2f * max);
			if (p < 0f)
				p += 2f * max;
			return p <= max ? p : 2f * max - p;
		}

		/// <summary>
		/// Greek-key ("meander") bands drawn with the vanilla pixel: two rails and a repeated key. Melee's bands sweep up and
		/// down the screen about once a second (video, clock 07:01-06:56); here two bands scroll at different speeds.
		/// </summary>
		private static void Bands(Ctx c, float a, float r, float g, float b, bool horizontalScroll)
		{
			for (int k = 0; k < 2; k++)
			{
				float period = k == 0 ? 220f : 330f;
				float y = ((c.T / period + k * 0.37f) % 1f) * (c.H * 1.3f) - c.H * 0.15f;
				float cell = (k == 0 ? 7f : 5f) * c.S;
				float sway = horizontalScroll ? c.T * 0.6f : (float)Math.Sin(c.T / 90f + k) * 40f * c.S;
				float alpha = a * (k == 0 ? 0.65f : 0.45f);
				Meander(c, y, cell, sway, r, g, b, alpha);
			}
		}

		/// <summary>The most Greek-key units drawn across one band.</summary>
		public const int MaxUnits = 64;

		// A Greek-key unit on a 6 x 8 grid (columns x rows); 1 = filled. The first and last rows are the rails.
		private static readonly string[] Key =
		{
			"111111",
			"000000",
			"111110",
			"100010",
			"101010",
			"101110",
			"100000",
			"111111",
		};

		private static void Meander(Ctx c, float y, float cell, float offset, float r, float g, float b, float a)
		{
			int cols = Key[0].Length;
			// at most MaxUnits keys across the screen (a very wide or tiny screen gets bigger cells, not thousands of sprites)
			cell = Math.Max(cell, c.W / (float)(MaxUnits * cols));
			float unit = cols * cell;
			// the rails are full rows: one sprite each
			c.Rect(FdTex.Pixel, -c.Qx, y, c.W, cell, r, g, b, a, additive: true);
			c.Rect(FdTex.Pixel, -c.Qx, y + (Key.Length - 1) * cell, c.W, cell, r, g, b, a, additive: true);
			float start = -((offset % unit) + unit) % unit - unit;
			for (float x0 = start; x0 < c.W + unit; x0 += unit)
				for (int row = 1; row < Key.Length - 1; row++)
				{
					string line = Key[row];
					int run = -1;
					for (int col = 0; col <= cols; col++)
					{
						bool on = col < cols && line[col] == '1';
						if (on && run < 0)
							run = col;
						else if (!on && run >= 0)
						{
							c.Rect(FdTex.Pixel, x0 + run * cell, y + row * cell, (col - run) * cell, cell, r, g, b, a, additive: true);
							run = -1;
						}
					}
				}
		}

		/// <summary>The corridor (Melee: blue-grey wall panels with small lights, key bands): the glowing mushroom far
		/// background (navy, small glows) over navy, dark panel columns, brighter key bands sliding sideways.</summary>
		private static void Corridor(Ctx c, float a)
		{
			c.Rect(FdTex.Pixel, 0, 0, c.W, c.H, 0.03f, 0.05f, 0.08f, a);
			// wall panels sliding past (Melee's wall texture is blue-grey plates with dark seams)
			float pw = c.W / 6.5f, phh = c.H / 3.2f, seam = 5f * c.S;
			float off = (c.T * 0.45f * c.S) % pw;
			var prow = new FdSchedule.Rng(c.Seed * 19 + 1);
			for (int row = 0; row < 4; row++)
				for (float x = -off - pw; x < c.W + pw; x += pw)
				{
					float y = row * phh - phh * 0.3f;
					float shade = 0.85f + 0.15f * (float)Math.Sin((x + c.T * 0.45f * c.S) * 0.013f + row * 1.7f);
					c.Rect(FdTex.Pixel, x + seam, y + seam, pw - 2 * seam, phh - 2 * seam, 0.08f * shade, 0.12f * shade, 0.17f * shade, a);
				}
			var (mw, mh) = c.Size(FdTex.MushroomFar);
			if (mw > 0)
			{
				// the glowing mushroom far layer gives the plates their small lights and a cold glow
				float sc = c.H / (float)mh * 0.6f;
				float tw = mw * sc, moff = (c.T * 0.3f) % tw;
				for (float x = -moff; x < c.W; x += tw)
					c.Rect(FdTex.MushroomFar, x, c.H - mh * sc, tw, mh * sc, 0.45f, 0.75f, 0.85f, a * 0.28f, additive: true);
			}
			var rng = new FdSchedule.Rng(c.Seed * 5 + 3);
			for (int i = 0; i < 40; i++)
			{
				float x = (rng.NextF() * (c.W + pw) - c.T * 0.45f * c.S) % (c.W + pw);
				if (x < 0) x += c.W + pw;
				float y = rng.NextF() * c.H;
				float on = (float)Math.Max(0, Math.Sin(c.T * 0.05f + i * 2.3f));
				c.Rect(FdTex.Pixel, x - pw * 0.5f, y, 5f * c.S, 2f * c.S, 0.7f, 0.9f, 1f, a * 0.7f * on, additive: true);
			}
			Circuit(c, a * 0.8f, 0.20f, 0.60f, 0.60f, 18, 0.25f);
			Bands(c, a, 0.45f, 0.95f, 0.90f, horizontalScroll: true);
		}

		/// <summary>Warp (Melee: speed streaks over the Milky Way, rocking): the Stardust gradient, the Perlin nebula, the
		/// Nebula sky's beams turning around the centre and flying outwards; the turn follows the rocking ramp.</summary>
		private static void Warp(Ctx c, float a)
		{
			c.Rect(FdTex.StardustGradient, 0, -c.H * 0.5f, c.W, c.H * 1.8f, 0.40f, 0.46f, 0.75f, a);
			Nebula(c, a * 0.7f, 0.30f, 0.30f, 0.90f, -0.15f + (float)Math.Sin(c.T / 200f) * 0.25f * c.Look.Spin, 0.5f);
			var (bw, bh) = c.Size(FdTex.NebulaBeam);
			float cx = c.W * 0.5f, cy = c.H * 0.45f, reach = (float)Math.Sqrt(c.W * c.W + c.H * c.H) * 0.6f;
			float turn = (float)Math.Sin(c.T / 120f) * 0.35f * c.Look.Spin;
			var rng = new FdSchedule.Rng(c.Seed * 3 + 17);
			for (int i = 0; i < 28; i++)
			{
				float ang = rng.NextF() * 6.2832f + turn;
				float speed = 0.004f + rng.NextF() * 0.006f;
				float d = ((c.T * speed + rng.NextF()) % 1f);
				float dist = d * d * reach;
				float len = (80f + d * 520f) * c.S;
				float x = cx + (float)Math.Cos(ang) * dist, y = cy + (float)Math.Sin(ang) * dist;
				float fade = Smooth01(d * 5f) * (1f - Smooth01((d - 0.8f) * 5f));
				c.Sprite(FdTex.NebulaBeam, x, y, Math.Max(2f, bw * 0.12f * c.S), len, ang - 1.5708f, 0.75f, 0.85f, 1f, a * fade * 0.9f, additive: true, oy: 0f);
			}
			Stars(c, a * 0.7f, 90, 0.9f);
		}

		/// <summary>High above the world (Melee: ground seen from above and clouds, fog light blue): the vanilla day sky,
		/// the far mountains low on the screen, vanilla clouds drifting past at two depths.</summary>
		private static void Sky(Ctx c, float a)
		{
			c.Rect(FdTex.DaySky, 0, -c.H * 0.3f, c.W, c.H * 1.4f, 1f, 1f, 1f, a);
			var (mw, mh) = c.Size(FdTex.FarMountains);
			if (mw > 0)
			{
				float sc = c.W / (float)mw * 0.9f;
				float tw = mw * sc, off = (c.T * 0.15f) % tw;
				for (float x = -off; x < c.W; x += tw)
					c.Rect(FdTex.FarMountains, x, c.H * 0.98f - mh * sc, tw, mh * sc, 0.80f, 0.88f, 1f, a * 0.9f);
			}
			var rng = new FdSchedule.Rng(c.Seed * 11 + 29);
			for (int i = 0; i < 16; i++)
			{
				FdTex tex = (i % 3) switch { 0 => FdTex.Cloud0, 1 => FdTex.Cloud5, _ => FdTex.Cloud10 };
				var (cw, ch) = c.Size(tex);
				bool near = i % 2 == 0;
				float sc = (near ? 2.2f : 1.3f) * c.S * (0.8f + rng.NextF() * 0.4f);
				float speed = near ? 1.6f : 0.7f;
				float span = c.W + cw * sc * 2f;
				float x = (rng.NextF() * span - c.T * speed) % span;
				if (x < 0) x += span;
				x -= cw * sc;
				float y = c.H * (near ? 0.55f + rng.NextF() * 0.4f : 0.15f + rng.NextF() * 0.5f);
				c.Rect(tex, x, y, cw * sc, ch * sc, 1f, 1f, 1f, a * (near ? 0.95f : 0.75f));
			}
		}

		/// <summary>The ripples (Melee: blue water caustics and sparkles over a random dark fog): the Aether look, stars,
		/// shimmering Perlin caustics in two layers moving apart, tinted by the fog colour, and sparkles.</summary>
		private static void Aether(Ctx c, float a)
		{
			var k = c.Look;
			c.Rect(FdTex.Pixel, 0, 0, c.W, c.H, k.TintR, k.TintG, k.TintB, a);
			Stars(c, a * 0.8f, 120, 0.9f);
			var (pw, ph) = c.Size(FdTex.Perlin);
			if (pw > 0)
			{
				// the fog colour sets the hue of the shimmer (normalised so a dark fog still shows a colour)
				float m = Math.Max(k.TintR, Math.Max(k.TintG, k.TintB));
				float hr = m > 0 ? k.TintR / m : 0.3f, hg = m > 0 ? k.TintG / m : 0.4f, hb = m > 0 ? k.TintB / m : 1f;
				float r = 0.20f + 0.45f * hr, g = 0.25f + 0.45f * hg, b = 0.45f + 0.45f * hb;
				float d1 = PingPong(c.T * 0.35f, pw * 0.5f), d2 = PingPong(c.T * 0.22f, ph * 0.65f);
				c.Sprite(FdTex.Perlin, c.W * 0.5f, c.H * 0.5f, c.W * 1.2f, c.H * 1.2f, 0f, r, g, b, a * 0.55f, additive: true,
				         sx: d1, sy: 0, sw: pw * 0.5f, sh: ph * 0.5f);
				c.Sprite(FdTex.Perlin, c.W * 0.5f, c.H * 0.5f, c.W * 1.9f, c.W * 1.9f, 0.6f, b, r, g, a * 0.35f, additive: true,
				         sx: 0, sy: d2, sw: pw * 0.35f, sh: ph * 0.35f);
			}
			Sparkles(c, a, 10, 0.8f, 0.9f, 1f);
		}
	}
}
