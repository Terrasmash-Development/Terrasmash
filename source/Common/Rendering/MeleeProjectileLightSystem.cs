// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// One host-world light per classified projectile uid per tick, and one bomb dust burst per explode transition.
	/// Posted from PostUpdateEverything, not from draw, so four viewports cannot double it. Off-screen articles still qualify.
	/// Session, menu, server and map guards match MeleeCharacterLightSystem. Per-slot body checks (dead, controller, host-moved)
	/// stay on that character light only. Bomb torch dust is the explosion's light: this system does not add a second one.
	/// The managed latch is cleared when the session is not ready and when EngineSession.Spawns changes.
	/// </summary>
	public sealed class MeleeProjectileLightSystem : ModSystem
	{
		readonly ProjectileLightPlanner _planner = new();
		readonly List<ItemSample> _samples = new();
		readonly List<LightRequest> _lights = new();
		readonly List<BurstRequest> _bursts = new();
		readonly HostBombSink _sink = new();

		public override void PostUpdateEverything()
		{
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer
				|| Main.instance?.GraphicsDevice == null)
			{
				_planner.Clear();
				return;
			}
			EngineSession session = EngineDriver.Session;
			Player local = Main.LocalPlayer;
			if (session?.Mesh == null || !session.Ready || EngineDriver.GaveUp
				|| local == null || !local.active)
			{
				_planner.Clear();
				return;
			}

			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			bool lightsOn = cfg == null || cfg.ProjectileLights;
			bool dustOn = cfg == null || cfg.BombExplosionDust;
			bool vanillaSound = cfg != null && cfg.BombVanillaExplosionSound;
			float scale = cfg == null ? 1f : cfg.ProjectileLightScale;

			_samples.Clear();
			int n = session.ItemCount;
			if (n > session.Items.Length) n = session.Items.Length;
			for (int i = 0; i < n; i++)
			{
				MtbItemState it = session.Items[i];
				_samples.Add(new ItemSample
				{
					Uid = it.Uid, Kind = it.Kind, Msid = it.Msid, PosX = it.PosX, PosY = it.PosY,
				});
			}
			// drawPorts 1: this hook runs once per tick. The planner ignores the count either way.
			_planner.Observe(session.Spawns, sessionReady: true, _samples, drawPorts: 1,
				lightsOn, dustOn, scale, _lights, _bursts);

			for (int i = 0; i < _lights.Count; i++)
			{
				LightRequest light = _lights[i];
				Vector2 world = EngineDriver.UnitsToWorld(light.PosX, light.PosY);
				if (!ProjectileLightPlanner.InsideMap(world.X, world.Y, Main.maxTilesX, Main.maxTilesY))
					continue;
				Lighting.AddLight(world, light.R, light.G, light.B);
			}
			for (int i = 0; i < _bursts.Count; i++)
			{
				BurstRequest burst = _bursts[i];
				Vector2 world = EngineDriver.UnitsToWorld(burst.PosX, burst.PosY);
				if (!ProjectileLightPlanner.InsideMap(world.X, world.Y, Main.maxTilesX, Main.maxTilesY))
					continue;
				BombBurstRecipe.Emit(_sink, world.X, world.Y, vanillaSound);
			}
		}

		sealed class HostBombSink : IBombBurstSink
		{
			public void SpawnDust(float left, float top, int width, int height, int type, int alpha, float scale, float velocityScale, bool noGravity)
			{
				int index = Dust.NewDust(new Vector2(left, top), width, height, type, 0f, 0f, alpha, default, scale);
				if ((uint)index >= (uint)Main.maxDust) return;
				Dust dust = Main.dust[index];
				if (dust == null) return;
				dust.velocity *= velocityScale;
				if (noGravity) dust.noGravity = true;
			}

			public int NextGoreType() => Main.rand.Next(BombBurstRecipe.GoreTypeMin, BombBurstRecipe.GoreTypeExclusiveMax);

			public void SpawnGore(float x, float y, int type, float scale, float velocityScale, float addX, float addY)
			{
				// The public host overload takes an entity source. The type-28 block passes position, zero velocity, type, scale.
				int index = Gore.NewGore(new EntitySource_Misc("MeleeProjectileBombBurst"), new Vector2(x, y), Vector2.Zero, type, scale);
				if ((uint)index >= (uint)Main.maxGore) return;
				Gore gore = Main.gore[index];
				if (gore == null) return;
				gore.velocity *= velocityScale;
				gore.velocity.X += addX;
				gore.velocity.Y += addY;
			}

			public void VanillaExplosionSound(float centerX, float centerY)
			{
				// Opt-in only. Native explosions already play their own effect. This does not replace it.
				SoundEngine.PlaySound(SoundID.Item14, new Vector2(centerX, centerY));
			}
		}
	}
}
