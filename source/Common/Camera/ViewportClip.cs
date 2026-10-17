// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// agent:g6-camera-viewport (R08, correction R2): the game-area clip of the world-space interface, where it really takes effect.
	/// tModLoader's GameInterfaceLayer.Draw (IL of the installed tModLoader.dll, read with Mono.Cecil) begins every layer's batch as
	/// Main.spriteBatch.Begin(sortMode, null, null, null, null /* rasterizer */, null, matrix), and FNA's 7-argument SpriteBatch.Begin
	/// (IL of the installed FNA.dll) turns that null into RasterizerState.CullCounterClockwise, whose scissor test is OFF; every
	/// shorter Begin overload calls the 7-argument one. So the device's ScissorRectangle and Main.Rasterizer never clip those layers.
	/// The clip is therefore a detour of that one method: while <see cref="Active"/> (set only around a clipped layer's own Draw by
	/// Common/UI/ViewportClipSystem.ScissoredLayer, game thread), the rasterizer the batch is begun with is replaced by a copy with the
	/// scissor test on (<see cref="Substitute"/>), the device's ScissorRectangle being the game area meanwhile. Nested End/Begin inside
	/// a layer (emote bubbles, entity markers) go through the same detour, so they are clipped too. Outside a clipped layer the detour
	/// passes everything through untouched. THIS FILE IS TERRARIA-FREE (FNA only): the offline ClipHost installs the same detour with
	/// MonoMod and proves the clip on a real FNA device; the mod installs it with tModLoader's MonoModHooks.Add.
	/// </summary>
	public static class ViewportClip
	{
		public delegate void orig_Begin(SpriteBatch self, SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState,
			DepthStencilState depthStencilState, RasterizerState rasterizerState, Effect effect, Matrix transformMatrix);

		public delegate void hook_Begin(orig_Begin orig, SpriteBatch self, SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState,
			DepthStencilState depthStencilState, RasterizerState rasterizerState, Effect effect, Matrix transformMatrix);

		/// <summary>True only while a clipped layer draws (the game thread): the detour substitutes the rasterizer.</summary>
		public static bool Active;

		/// <summary>How many Begin calls were given the scissor rasterizer (diagnostics, tests).</summary>
		public static long Substitutions;

		private static readonly Dictionary<RasterizerState, RasterizerState> Cache = new(ReferenceEqualityComparer.Instance);

		/// <summary>FNA's 7-argument SpriteBatch.Begin, the one every overload ends in (the method to detour).</summary>
		public static MethodInfo BeginMethod => typeof(SpriteBatch).GetMethod("Begin", new[]
		{
			typeof(SpriteSortMode), typeof(BlendState), typeof(SamplerState), typeof(DepthStencilState), typeof(RasterizerState), typeof(Effect), typeof(Matrix),
		});

		/// <summary>
		/// The same rasterizer with the scissor test on: the state itself when it already has it, else a cached copy (null is what FNA
		/// would make of it, CullCounterClockwise). States are immutable once bound, so a copy is made, never the original changed.
		/// </summary>
		public static RasterizerState Substitute(RasterizerState of)
		{
			of ??= RasterizerState.CullCounterClockwise;
			if (of.ScissorTestEnable)
				return of;
			if (Cache.TryGetValue(of, out RasterizerState s) && !s.IsDisposed)
				return s;
			s = new RasterizerState
			{
				CullMode = of.CullMode,
				FillMode = of.FillMode,
				DepthBias = of.DepthBias,
				SlopeScaleDepthBias = of.SlopeScaleDepthBias,
				MultiSampleAntiAlias = of.MultiSampleAntiAlias,
				ScissorTestEnable = true,
				Name = (of.Name ?? "RasterizerState") + "+scissor",
			};
			Cache[of] = s;
			return s;
		}

		/// <summary>The detour body (signature of MonoMod's hook delegate for <see cref="BeginMethod"/>).</summary>
		public static void BeginHook(orig_Begin orig, SpriteBatch self, SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState,
			DepthStencilState depthStencilState, RasterizerState rasterizerState, Effect effect, Matrix transformMatrix)
		{
			if (Active)
			{
				rasterizerState = Substitute(rasterizerState);
				Substitutions++;
			}
			orig(self, sortMode, blendState, samplerState, depthStencilState, rasterizerState, effect, transformMatrix);
		}

		/// <summary>The delegate to install on <see cref="BeginMethod"/>.</summary>
		public static hook_Begin Hook => BeginHook;
	}
}
