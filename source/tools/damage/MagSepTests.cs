// SPDX-License-Identifier: GPL-3.0-or-later
// Lot DD, H5 (inv-astra-3): two fighters off the same part of the screen got one opaque magnifier bubble over the other. This runs the
// REAL placement block of MagnifierSystem.DrawLayer (dd_hosts.py) with HostMagnifierMath, over stubs of what needs the game. The
// screen's half height and the bubble's radius are made-up round sizes; the edge the bubbles ride is the player's converted magnifier_math.json,
// so without TERRASMASH_TEST_DATA the suite reports TEST SKIP.
using MeleeTerraria.Common.Multiplayer;
using Microsoft.Xna.Framework;

namespace Microsoft.Xna.Framework
{
	public struct Matrix { }
	public struct Vector2
	{
		public float X, Y;
		public Vector2(float x, float y) { X = x; Y = y; }
		public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
		public static Vector2 Transform(Vector2 v, Matrix m) => v;
	}
}

namespace Microsoft.Xna.Framework.Graphics
{
	public class PresentationParameters { public int BackBufferWidth, BackBufferHeight; }
}

namespace Terraria
{
	using Microsoft.Xna.Framework.Graphics;
	public class GraphicsDevice { public PresentationParameters PresentationParameters = new(); }
	public class GameView { public Matrix TransformationMatrix; }
	public class Main
	{
		public static Main instance = new();
		public GraphicsDevice GraphicsDevice = new();
		public static int screenWidth, screenHeight;
		public static Vector2 screenPosition;
		public static GameView GameViewMatrix = new();
	}
}

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>The fighters' places are given in screen pixels: no contract, the legacy transform is the identity.</summary>
	public sealed class ViewportContract
	{
		public static ViewportContract Current = new();
		public static bool Published => false;
		public bool Valid => false;
		public void WorldToScreen(float x, float y, out double px, out double py) { px = x; py = y; }
	}
	static class HostVisibility { public static bool UsesHostView => true; public static int Bits; public static int Publish(object session) => Bits; }
	static class EngineDriver { public static object Session; public static Vector2 UnitsToWorld(float x, float y) => new(x, y); }
	static class CameraLimitSystem { public static int OffscreenBits => 0; }
	static class MeleeCore { public static int HiddenSlot => -1; }
	public readonly struct HudView
	{
		public readonly float X, Y, W, H;
		public HudView(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
	}
	static class HudSystem
	{
		public sealed class Size { public float HalfHeight = 24f; }
		public static readonly Size Layout = new();
		public static HudView View(int w, int h)
		{
			float vw = Math.Min(w, h * 16f / 9f), vh = vw * 9f / 16f;
			return new HudView((w - vw) / 2f, (h - vh) / 2f, vw, vh);
		}
	}
	static class MeleeCameraSystem { public static PixelRect VisibleRectFor(int w, int h) => new(0, 0, w, h); }
	sealed class Model { public float DrawnRadius() => 3.3f; }

	static partial class MagSepHost
	{
		const int MaxSlots = 4;
		public sealed class Bubble { public bool Shown; public MagnifierMath.Bubble Place; public float TargetX, TargetY; }
		public static readonly Bubble[] Bubbles = { new(), new(), new(), new() };
		static readonly Model _model = new();

		/// <summary>One drawn frame with these fighters (screen pixels) off screen.</summary>
		public static MagnifierMath.Bubble[] Frame(int w, int h, params (float X, float Y)[] fighters)
		{
			Terraria.Main.screenWidth = w;
			Terraria.Main.screenHeight = h;
			var pp = Terraria.Main.instance.GraphicsDevice.PresentationParameters;
			pp.BackBufferWidth = w;
			pp.BackBufferHeight = h;
			HostVisibility.Bits = (1 << fighters.Length) - 1;
			for (int k = 0; k < 4; k++)
			{
				Bubbles[k].Shown = k < fighters.Length;
				if (k < fighters.Length)
					(Bubbles[k].TargetX, Bubbles[k].TargetY) = fighters[k];
			}
			Place();
			return Bubbles.Take(fighters.Length).Select(b => b.Place).ToArray();
		}
	}
}

namespace Tests
{
	using MeleeTerraria.Common.UI.Hud;

	static class MagSepTests
	{
		static int _passed, _failed;

		static void Test(string what, bool ok, string detail = "")
		{
			if (ok) _passed++; else _failed++;
			Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail == "" ? "" : " [" + detail + "]")}");
		}

		const float Diameter = 2 * 3.3f, Half = 24f;

		static MagnifierMath.Bubble Alone(int w, int h, (float X, float Y) at)
		{
			HudView v = HudSystem.View(w, h);
			return HostMagnifierMath.PlaceInRect(at.X, at.Y, 0, 0, w, h, v.X, v.Y, v.W, v.H, Half);
		}

		static float Closest(MagnifierMath.Bubble[] b)
		{
			float least = float.MaxValue;
			for (int i = 0; i < b.Length; i++)
				for (int j = i + 1; j < b.Length; j++)
					least = Math.Min(least, MathF.Sqrt((b[i].HudX - b[j].HudX) * (b[i].HudX - b[j].HudX) + (b[i].HudY - b[j].HudY) * (b[i].HudY - b[j].HudY)));
			return least;
		}

		/// <summary>The rectangle the bubbles' centres ride, HUD units: what PlaceInRect gives a fighter straight right and straight up.</summary>
		static bool OnEdge(int w, int h, MagnifierMath.Bubble b)
		{
			float hx = Alone(w, h, (w * 10, h / 2f)).HudX, hy = Alone(w, h, (w / 2f, -h * 10)).HudY;
			bool inside = Math.Abs(b.HudX) <= hx + 0.01f && Math.Abs(b.HudY) <= hy + 0.01f;
			return inside && (Math.Abs(Math.Abs(b.HudX) - hx) < 0.01f || Math.Abs(Math.Abs(b.HudY) - hy) < 0.01f);
		}

		static bool Aimed(int w, int h, (float X, float Y) at, MagnifierMath.Bubble b)
		{
			HudView v = HudSystem.View(w, h);
			float ppu = v.H / (2 * Half);
			float x = (at.X - v.X - v.W / 2) / ppu, y = (v.Y + v.H / 2 - at.Y) / ppu;
			return Math.Abs(MathF.Atan2(y - b.HudY, x - b.HudX) - b.ArrowRadians) < 1e-3f;
		}

		static int Main()
		{
			if (!MeleeTerraria.Common.Configs.TestData.Real)
			{
				Console.WriteLine("TEST SKIP needs converted data: magnifier separation (magnifier_math.json)");
				return 0;
			}
			foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3440, 1440), (800, 600) })
			{
				string size = $"{w}x{h}";
				float cx = w / 2f, cy = h / 2f;
				var places = new (string Name, (float, float)[] At)[]
				{
					("two off the right edge, a little apart", new[] { (w + 200f, cy - 5), (w + 260f, cy + 5) }),
					("two at the very same place", new[] { (-300f, cy + 40), (-300f, cy + 40) }),
					("two in a corner", new[] { (w * 2f, -h * 0.5f), (w * 2f + 30, -h * 0.5f) }),
					("three off the top", new[] { (cx - 10, -400f), (cx, -400f), (cx + 10, -400f) }),
					("four off the same part of the bottom", new[] { (cx, h + 300f), (cx + 1, h + 300f), (cx + 2, h + 300f), (cx + 3, h + 300f) }),
				};
				foreach (var (name, at) in places)
				{
					var b = MagSepHost.Frame(w, h, at);
					Test($"{size}, {name}: no bubble covers another", Closest(b) >= Diameter - 0.01f, $"closest centres {Closest(b):F2}, a bubble is {Diameter:F2} wide");
					Test($"{size}, {name}: every bubble stays on the edge", b.All(p => OnEdge(w, h, p)));
					Test($"{size}, {name}: every arrow still points at its fighter", Enumerable.Range(0, at.Length).All(k => Aimed(w, h, at[k], b[k])));
				}

				// The order along the edge is the fighters': the higher fighter's bubble is the higher one, whichever slot it has.
				var r = MagSepHost.Frame(w, h, (w + 200f, cy - 5), (w + 200f, cy + 5));
				var s = MagSepHost.Frame(w, h, (w + 200f, cy + 5), (w + 200f, cy - 5));
				Test($"{size}: the higher fighter keeps the higher bubble", r[0].HudY > r[1].HudY && s[1].HudY > s[0].HudY, $"{r[0].HudY:F2} {r[1].HudY:F2} / {s[0].HudY:F2} {s[1].HudY:F2}");

				// Bubbles that cover nothing are exactly where they were before.
				var apart = new[] { (w * 2f, cy), (-w * 1f, cy), (cx, -h * 1f), (cx, h * 2f) };
				var a = MagSepHost.Frame(w, h, apart);
				Test($"{size}: bubbles that cover nothing are not moved", Enumerable.Range(0, 4).All(k => a[k].Equals(Alone(w, h, apart[k]))));
				var one = MagSepHost.Frame(w, h, (w + 200f, cy));
				Test($"{size}: a single bubble is not moved", one[0].Equals(Alone(w, h, (w + 200f, cy))));
			}

			// Anywhere round the screen, bunched up: 2 to 4 fighters within a few degrees of one another, corners included.
			var random = new Random(1225);
			int covered = 0, off = 0, aimed = 0;
			float worst = float.MaxValue;
			for (int n = 0; n < 40000; n++)
			{
				int w = 1280, h = n % 2 == 0 ? 720 : 960;
				double angle = random.NextDouble() * Math.PI * 2, spread = n % 4 < 2 ? 0.02 : 0.2;
				var at = new (float X, float Y)[2 + n % 3];
				for (int k = 0; k < at.Length; k++)
				{
					double t = angle + (random.NextDouble() - 0.5) * spread;
					at[k] = ((float)(w / 2.0 + Math.Cos(t) * w * 2), (float)(h / 2.0 + Math.Sin(t) * w * 2));
				}
				var b = MagSepHost.Frame(w, h, at);
				float c = Closest(b);
				worst = Math.Min(worst, c);
				if (c < Diameter - 0.01f) covered++;
				if (!b.All(p => OnEdge(w, h, p))) off++;
				if (!Enumerable.Range(0, at.Length).All(k => Aimed(w, h, at[k], b[k]))) aimed++;
			}
			Test("40000 bunched frames: no bubble covers another, all on the edge, all arrows on their fighters", covered == 0 && off == 0 && aimed == 0,
				$"covered {covered}, off the edge {off}, misaimed {aimed}, closest {worst:F3}");

			Console.WriteLine(_failed == 0 ? $"TEST PASS magnifier separation ({_passed} checks)" : $"TEST FAIL magnifier separation ({_failed} of {_passed + _failed})");
			return _failed == 0 ? 0 : 1;
		}
	}
}
