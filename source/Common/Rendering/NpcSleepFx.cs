// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// The Zzz bubbles over a Terraria NPC put to sleep. Terraria-free, so a test host runs the same code offscreen.
	/// The native engine cannot spawn an effect for something that is not a fighter, so this class replays one particle
	/// from a recipe. tools/gen_combat_data.py writes that recipe into the data-root file combat/combat.json, and
	/// <see cref="TryApply"/> loads it. Until a complete recipe is loaded, nothing is emitted and <see cref="Pose"/>
	/// reports an empty particle. There is no copy of the disc numbers in this file.
	/// </summary>
	public sealed class NpcSleepFx
	{
		/// <summary>One complete sleep particle, as combat.json describes it. Absent fields keep the effect off.</summary>
		public struct SleepRecipe
		{
			public int Life, FadeTicks, TexGroup, TexPose, TexPalette;
			public int StartFirst, StartStep, StartCount, LoopFirst, LoopPeriod, LoopStep, LoopCount;
			public float Rise, Spin, SpreadStart, SpreadPerRise, SizeStart, SizeEnd;
			public float StartX, StartY, LoopX, LoopY;
			public uint Kind, Prim, Env, Mat, AlphaCompare;
		}

		static SleepRecipe _r;
		static bool _ready;

		/// <summary>True after <see cref="TryApply"/> accepted a recipe.</summary>
		public static bool Ready => _ready;

		public static int ZzzLife => _r.Life;
		public static float RiseSpeed => _r.Rise;
		public static float SpinPerTick => _r.Spin;
		public static float SpreadStart => _r.SpreadStart;
		public static float SpreadPerRise => _r.SpreadPerRise;
		public static float SizeStart => _r.SizeStart;
		public static float SizeEnd => _r.SizeEnd;
		public static int FadeTicks => _r.FadeTicks;
		public static int TexGroup => _r.TexGroup;
		public static int TexPose => _r.TexPose;
		public static int TexPalette => _r.TexPalette;
		public static uint Kind => _r.Kind;
		public static uint PrimRgb => _r.Prim;
		public static uint Env => _r.Env;
		public static uint Mat => _r.Mat;
		public static uint AlphaCompare => _r.AlphaCompare;

		/// <summary>Accepts a recipe whose schedule and lifetime can be stepped without dividing by zero. Anything else leaves the effect off.</summary>
		public static bool TryApply(in SleepRecipe recipe)
		{
			_ready = false;
			_r = default;
			if (recipe.StartFirst < 0 || recipe.LoopFirst < 0 || recipe.StartCount <= 0 || recipe.LoopCount <= 0
			    || recipe.SizeStart <= 0 || recipe.SizeEnd <= 0 || recipe.FadeTicks > recipe.Life
			    || recipe.Life <= 0 || recipe.FadeTicks <= 0 || recipe.StartStep <= 0 || recipe.LoopPeriod <= 0 || recipe.LoopStep <= 0)
				return false;
			if (!Finite(recipe.Rise) || !Finite(recipe.Spin) || !Finite(recipe.SpreadStart) || !Finite(recipe.SpreadPerRise)
			    || !Finite(recipe.SizeStart) || !Finite(recipe.SizeEnd) || !Finite(recipe.StartX) || !Finite(recipe.StartY)
			    || !Finite(recipe.LoopX) || !Finite(recipe.LoopY))
				return false;
			_r = recipe;
			_ready = true;
			return true;
		}

		static bool Finite(float v) => float.IsFinite(v);

		/// <summary>Terraria pixels per unit of the effect, scaled from the NPC's height against a player-sized sprite. This clamp is the host's, not a disc table.</summary>
		public const float PlayerHeightPx = 42f, MinScale = 0.75f, MaxScale = 2.5f;
		private const int MaxLive = 8;

		/// <summary>One Zzz this frame: world pixels (x, y), depth in units (z, + toward the camera), half extent in units, alpha 0..255.</summary>
		public struct Puff { public float X, Y, Z, Size; public int Alpha; }

		private struct Live { public float Gx, Gy, Scale, Theta0; public int Age; }

		/// <summary>Set by EffectsRenderer every draw frame: the Zzz of NPCs is being painted.</summary>
		public static bool Drawn;

		private readonly Live[] _live = new Live[MaxLive];
		private int _count, _age = -1;
		private uint _rng = 0x9E3779B9u;

		/// <summary>True while any Zzz is alive.</summary>
		public bool Alive => _count > 0;
		public int Count => _count;
		/// <summary>True between <see cref="Begin"/> and <see cref="End"/>.</summary>
		public bool Emitting => _age >= 0;

		public void Begin(uint seed)
		{
			_age = 0;
			_rng = seed == 0 ? 0x9E3779B9u : seed;
		}

		public void End() => _age = -1;

		public void Clear() { _count = 0; _age = -1; }

		/// <summary>Scale of the effect for an NPC of this pixel height: 1 for a player-sized one.</summary>
		public static float ScaleFor(float heightPx) => Math.Clamp(heightPx / PlayerHeightPx, MinScale, MaxScale);

		/// <summary>0 nothing, 1 a start spawn, 2 a loop spawn at sleep tick <paramref name="age"/> (0 = the tick the sleep began). 0 until a recipe is loaded.</summary>
		public static int ScheduleAt(int age)
		{
			if (!_ready)
				return 0;
			int s = age - _r.StartFirst;
			if (s >= 0 && s % _r.StartStep == 0 && s / _r.StartStep < _r.StartCount) return 1;
			int l = age - _r.LoopFirst;
			if (l >= 0)
			{
				int row = l % _r.LoopPeriod;
				if (row % _r.LoopStep == 0 && row / _r.LoopStep < _r.LoopCount) return 2;
			}
			return 0;
		}

		/// <summary>
		/// One game tick. Ages the live Zzz (dropping the dead), then, while emitting, spawns the one the recipe schedules at this
		/// sleep tick. (headX, headY) is the NPC's top-centre in world pixels, <paramref name="dir"/> its facing (+1 / -1).
		/// </summary>
		public void Tick(float headX, float headY, int dir, float heightPx)
		{
			int w = 0;
			int life = ZzzLife;
			for (int i = 0; i < _count; i++)
			{
				Live p = _live[i];
				if (life <= 0 || ++p.Age >= life) continue;
				_live[w++] = p;
			}
			_count = w;
			if (_age < 0) return;
			int kind = ScheduleAt(_age++);
			if (kind == 0 || _count >= MaxLive) return;
			float scale = ScaleFor(heightPx), px = MeleeUnits.ToPixels * scale;
			float ox = kind == 1 ? _r.StartX : _r.LoopX, oy = kind == 1 ? _r.StartY : _r.LoopY;
			// The head bone sits a little under the top of the NPC; the offset is forward (facing) and up.
			_live[_count++] = new Live
			{
				Gx = headX + (dir < 0 ? -1 : 1) * ox * px,
				Gy = headY + 0.2f * heightPx - oy * px,
				Scale = scale,
				Theta0 = NextFloat() * (2f * MathF.PI),
				Age = 0,
			};
		}

		private float NextFloat()
		{
			_rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5;   // xorshift32: private, never the game's RNG
			return (_rng >> 8) * (1f / 16777216f);
		}

		/// <summary>
		/// The particle at <paramref name="age"/> ticks old, relative to its generator, in Melee units: a helix around the
		/// rise axis, then size and alpha from the recipe. Empty until a recipe is loaded. The first published frame is
		/// already the first update (age 0 is step 1).
		/// </summary>
		public static void Pose(float theta0, int age, out float dx, out float dy, out float dz, out float size, out int alpha)
		{
			if (!_ready)
			{
				dx = dy = dz = size = 0f;
				alpha = 0;
				return;
			}
			int k = age + 1;
			float vz = _r.Rise * k;
			float radius = _r.SpreadStart + vz * _r.SpreadPerRise;
			float th = theta0 + _r.Spin * k;
			dx = radius * MathF.Cos(th);
			dz = -radius * MathF.Sin(th);
			dy = vz;
			size = _r.SizeStart + (_r.SizeEnd - _r.SizeStart) * age / _r.Life;
			int left = _r.Life - age;
			alpha = left >= _r.FadeTicks ? 255 : Math.Max(0, (int)MathF.Floor(255f * left / _r.FadeTicks - 0.5f));
		}

		public Puff Get(int i)
		{
			Live p = _live[i];
			Pose(p.Theta0, p.Age, out float dx, out float dy, out float dz, out float size, out int alpha);
			float px = MeleeUnits.ToPixels * p.Scale;
			return new Puff { X = p.Gx + dx * px, Y = p.Gy - dy * px, Z = dz * p.Scale, Size = size * p.Scale, Alpha = alpha };
		}
	}
}
