// SPDX-License-Identifier: GPL-3.0-or-later
// standinshield: the plain disc drawn while Melee's own shield effect cannot be. The REAL FighterDrawLayer.StandInShield.cs and ShieldRule
// (HitBridgeLogic.cs) against the few stubs below. Every number asked for here is a relation (smaller, wider, same), not a size of the game.
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.DrawLayers;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Rendering;
using Terraria.DataStructures;

int passed = 0, failed = 0;
void Check(bool ok, string what)
{
	if (ok) passed++; else failed++;
	Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
}

var s = new EngineSession();
for (int i = 1; i < 4; i++) s.OtherStates[i].PosX = 100f * i;
List<DrawData> Draw(bool local = true)
{
	var d = new PlayerDrawSet { DrawDataCache = new() };
	FighterDrawLayer.Shields(ref d, s, local ? new Vector2(10f, 200f) : null);
	return d.DrawDataCache;
}
void All(int action, float health)
{
	s.State.ActionState = action; s.State.ShieldHealth = health;
	for (int i = 1; i < 4; i++) { s.OtherStates[i].ActionState = action; s.OtherStates[i].ShieldHealth = health; }
}

All(ShieldRule.Guard, 40f);
EffectsRenderer.DrawsMeleeShields = true;
Check(Draw().Count == 0, "Melee's own shield is drawn: no disc on top of it");
EffectsRenderer.DrawsMeleeShields = false;
var four = Draw();
Check(four.Count == 4, $"the effects cannot be drawn: one disc per raised shield (4, got {four.Count})");
Check(Draw(local: false).Count == 3, "slot 0 out of the match (the Terrarian plays): only the other three");
Check(four.Count == 4 && four[0].Colour.R == 10 && four[1].Colour.R == 11 && four[2].Colour.R == 99, "each disc in its port's colour, grey for a CPU");
Check(four.Count == 4 && four[0].Colour.Alpha is > 0f and < 1f, "see-through");
Check(four.Count == 4 && four[0].Position.X == 10f && four[0].Position.Y < 200f && four[1].Position.X == 100f, "over each fighter, above its feet");
s.Present[2] = false;
Check(Draw().Count == 3, "an empty slot has none");
s.Present[2] = true;

float Scale(float h) { All(ShieldRule.Guard, h); var d = Draw(); return d.Count > 0 ? d[0].Scale : 0f; }
float full = Scale(50f), half = Scale(25f), low = Scale(1f);
Check(full > half && half > low && low > 0f, $"the disc shrinks with the shield's health ({full} > {half} > {low} > 0)");
Check(Scale(0f) == 0f && Scale(-5f) == 0f, "a broken shield has none");
Check(Scale(1e6f) < full * 2f, "never a giant disc");

foreach (int up in new[] { ShieldRule.GuardOn, ShieldRule.Guard, ShieldRule.GuardSetOff, ShieldRule.GuardReflect })
{
	All(up, 40f);
	Check(Draw().Count == 4, "shield up in state " + up);
}
foreach (int down in new[] { 0, 14, ShieldRule.GuardOff, 212 })
{
	All(down, 40f);
	Check(Draw().Count == 0, "no shield in state " + down);
}

// Both layers that draw fighters ask for it: the player's own layer and the one for companions alone.
string layers = Path.Combine(args[0], "DrawLayers");
Check(Regex.IsMatch(File.ReadAllText(Path.Combine(layers, "FighterDrawLayer.cs")), @"^\t\t\tDrawStandInShields\(ref drawInfo, s, pos\);", RegexOptions.Multiline), "FighterDrawLayer draws it");
Check(Regex.IsMatch(File.ReadAllText(Path.Combine(layers, "TerrarianCompanions.cs")), @"^ +DrawStandInShields\(ref draw, s, null\);", RegexOptions.Multiline), "TerrarianCompanions draws it");

Console.WriteLine($"TEST {(failed == 0 ? "PASS" : "FAIL")}: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

namespace Microsoft.Xna.Framework
{
	public struct Vector2
	{
		public float X, Y;
		public Vector2(float x, float y) { X = x; Y = y; }
		public Vector2(float v) { X = Y = v; }
		public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
	}
	public struct Rectangle { }
	public struct Color
	{
		public int R; public float Alpha;
		public static Color White => new() { R = 255, Alpha = 1f };
		public static Color operator *(Color c, float k) => new() { R = c.R, Alpha = c.Alpha * k };
	}
}
namespace Microsoft.Xna.Framework.Graphics
{
	public enum SpriteEffects { None }
	public class GraphicsDevice { }
	public class Texture2D
	{
		public bool IsDisposed;
		public Texture2D(GraphicsDevice d, int w, int h) { }
		public void SetData(Color[] c) { }
	}
}
namespace Terraria
{
	public class Main
	{
		public static bool dedServ;
		public static Main instance = new();
		public static Microsoft.Xna.Framework.Vector2 screenPosition;
		public Microsoft.Xna.Framework.Graphics.GraphicsDevice GraphicsDevice = new();
	}
}
namespace Terraria.DataStructures
{
	using Microsoft.Xna.Framework.Graphics;
	public struct PlayerDrawSet { public List<DrawData> DrawDataCache; }
	public struct DrawData
	{
		public Vector2 Position; public Color Colour; public float Scale;
		public DrawData(Texture2D t, Vector2 p, Rectangle? r, Color c, float rot, Vector2 origin, float scale, SpriteEffects fx) { Position = p; Colour = c; Scale = scale; }
	}
}
namespace MeleeTerraria.Common.Rendering { public static class EffectsRenderer { public static bool DrawsMeleeShields; } }
namespace MeleeTerraria.Common.Engine
{
	public static class CpuDummies { public static readonly Color CpuMarkerColor = new Color { R = 99, Alpha = 1f }; }
	public static class EngineDriver { public static Vector2 UnitsToWorld(float x, float y) => new(x, y); }
	public class EngineSession
	{
		public MtbFighterState State;
		public MtbFighterState[] OtherStates = new MtbFighterState[4];
		public bool[] Present = { true, true, true, true };
		public bool HasOther(int slot) => Present[slot];
		public bool IsDummy(int slot) => slot == 2;
	}
}
namespace MeleeTerraria.Common.DrawLayers
{
	public partial class FighterDrawLayer
	{
		static Color MarkerColour(int port, Color? colour) => colour ?? new Color { R = 10 + port, Alpha = 1f };
		public static void Shields(ref PlayerDrawSet d, EngineSession s, Vector2? feet) => DrawStandInShields(ref d, s, feet);
	}
}
