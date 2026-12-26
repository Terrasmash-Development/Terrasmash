// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>One effects render target drawn this frame: a layer (0 behind the fighters, 1 in front).</summary>
	public sealed class EffectsView
	{
		public RenderTarget2D Rt => Target.Rt;
		internal readonly EffectsTarget<RenderTarget2D> Target = new(rt => rt.IsDisposed);
		public float CxU, CyU;       // centre in Melee units
		public float DrawScale = 1f; // 1 / zoom: one RT texel = one screen pixel (bigger when the box did not fit: EffectsTargetSize)
		public Vector2 World;        // the centre in world pixels
		public long Frame = -1;
		public EffectsPainter.Stats Stats;
	}

	/// <summary>
	/// Melee's own effects (particles and effect models: the fireball's flames, hit sparks, dust, the shield bubble...)
	/// drawn in Terraria from what melee_core.dll READS of its simulation (MTB v2.10 effects channel, NativeEffects;
	/// docs/MELEE_EFFECTS.md "Implementación"). The DLL simulates them inside mtb_step and they consume the game's RNG,
	/// so nothing here re-simulates anything: every draw frame reads the particles, the effect models with their poses and
	/// materials, and paints them with EffectsPainter (Melee's display formulas) into two render targets: what is behind
	/// the fighters (z &lt; 0, Melee's camera looks from +Z) and what is in front. FighterDrawLayer adds the first before the
	/// fighters and the second after them (the only hook: DrawLayer). Textures and models come from the user's own disc,
	/// converted by tools/model_convert --effects into &lt;ModelsDir&gt;/effects (private, never in the mod).
	/// Hook: Main.OnPreDraw, outside any SpriteBatch, like FighterRenderer; device state saved and restored. Any failure
	/// turns the effects off until the mod reloads (logged), never the fighters. Without the DLL's channel or the
	/// converted banks nothing is drawn and that is said once in client.log.
	/// </summary>
	public class EffectsRenderer : ModSystem
	{
		private const float MarginUnits = 2f;
		private static readonly EffectsView[] Views = { new(), new() };
		private static readonly EffectsFrame Frame = new();
		private static readonly MtbFxBank[] Banks = new MtbFxBank[64];
		private static MtbEffect[] _effects = new MtbEffect[64];
		private static readonly FxBankNames BankNames = new(Banks.Length);
		private static EffectsAssets _assets;
		private static string _modelsDir;
		private static Effect _fx;
		private static bool _hooked, _failed, _loggedFirst, _loggedOff, _npcSleepReady;
		private static long _frame;
		private static int _statN;
		private static double _sumMs, _maxMs;
		private static int _maxParticles, _maxModels;
		private static string _offWhy;

		/// <summary>
		/// True when this frame's effects are drawn by this renderer with the user's common bank (EfCoData) converted: Melee's
		/// own shield bubble is one of them, so FighterDrawLayer's stand-in bubble is not drawn on top of it.
		/// </summary>
		public static bool DrawsMeleeShields { get; private set; }

		public override void Load()
		{
			if (Main.dedServ)
				return;
			Main.OnPreDraw += OnPreDraw;
			Main.OnTickForThirdPartySoftwareOnly += ReleaseIdleTargets;   // every update tick: in a world, in the menu, minimized
			Main.OnResolutionChanged += ReleaseTargets;
			_hooked = true;
		}

		public override void Unload()
		{
			if (_hooked)
			{
				Main.OnPreDraw -= OnPreDraw;
				Main.OnTickForThirdPartySoftwareOnly -= ReleaseIdleTargets;
				Main.OnResolutionChanged -= ReleaseTargets;
				_hooked = false;
			}
			Main.QueueMainThreadAction(DisposeAll);
		}

		public override void OnWorldLoad()
		{
			_loggedOff = false;
			_offWhy = null;
			KoBlasts.Reset();
			if (_hooked) Main.QueueMainThreadAction(WarmCommon);
		}

		private static void WarmCommon()
		{
			if (!_hooked || _failed || LabNo3D || !EngineConfig.Enabled) return;
			try
			{
				EnsureAssets(Main.instance.GraphicsDevice, ModContent.GetInstance<EngineConfig>());
				if (_assets.RootExists) Preload("EfCoData");
			}
			catch (Exception e) { Log($"common bank preload deferred: {e.Message}"); }
		}

		private static string EnsureAssets(GraphicsDevice gd, EngineConfig cfg)
		{
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(cfg.ModelsDir);
			if (_assets == null || _assets.Gd != gd || !string.Equals(_modelsDir, dir, StringComparison.OrdinalIgnoreCase))
			{
				KirbyPreloadHooks.ReplaceAssets(KirbyPreload.Active, _assets, FighterRenderer.EvictKirbyCopyModels, FighterRenderer.ClearKirbyCopyShapes);
				_assets?.Dispose();
				_modelsDir = dir;
				_assets = new EffectsAssets(gd, Path.Combine(dir, "effects")) { Log = m => ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[fx] " + m) };
			}
			return dir;
		}

		/// <summary>The render targets of a layer nothing has been drawn in for a while are given back (EffectsTarget).</summary>
		private static void ReleaseIdleTargets()
		{
			long now = Environment.TickCount64;
			foreach (var v in Views)
				v.Target.ReleaseIdle(now);
		}

		/// <summary>The screen has another size: the next draw asks for what it needs now.</summary>
		private static void ReleaseTargets(Vector2 screen)
		{
			foreach (var v in Views)
				v.Target.Release();
		}

		private static RenderTarget2D NewTarget(GraphicsDevice gd, int w, int h)
			=> new(gd, w, h, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);

		private static void DisposeAll()
		{
			foreach (var v in Views) { v.Target.Release(); v.Frame = -1; }
			KirbyPreload.Active.Reset();
			KirbyPreloadHost.Forget();
			_assets?.Dispose(); _assets = null;
			_fx?.Dispose(); _fx = null;
			EffectsPainter.DisposeStatics();
			NativeEffects.Unbind();
			_failed = false;
			DrawsMeleeShields = false;
		}

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[fx] " + m);

		/// <summary>Said once per reason and world: why no effect is drawn.</summary>
		private static void Off(string why)
		{
			if (_offWhy == why && _loggedOff) return;
			_offWhy = why;
			_loggedOff = true;
			Log("Melee effects are not drawn: " + why);
		}

		// LAB ONLY: MELEE_LAB_NO3D=1 (with MELEE_LAB=1 and the lab's save folder) is the reference run without any 3D
		// drawing; the effects stay off too, so nothing is read from the engine in that run (FighterRenderer's rule).
		private static bool? _labNo3D;
		private static bool LabNo3D
		{
			get
			{
				if (_labNo3D.HasValue) return _labNo3D.Value;
				bool on = false;
				try
				{
					on = Environment.GetEnvironmentVariable("MELEE_LAB") == "1" && Environment.GetEnvironmentVariable("MELEE_LAB_NO3D") == "1"
					     && global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath));
				}
				catch { on = false; }
				_labNo3D = on;
				return on;
			}
		}

		private static bool ShouldDraw(out EngineConfig cfg)
		{
			cfg = null;
			if (Main.gameMenu || Main.dedServ || _failed || LabNo3D || !EngineConfig.Enabled) return false;
			cfg = ModContent.GetInstance<EngineConfig>();
			Player p = Main.LocalPlayer;
			if (cfg == null || p == null || !p.active || (!p.GetModPlayer<MeleePlayer>().MeleeModeActive || !EngineDriver.Active(p)) && !EngineDriver.CompanionsOnly) return false;
			EngineSession s = EngineDriver.Session;
			if (s == null || !s.Ready || !s.HasFighter || s.Mesh == null) return false;
			if (!NativeEffects.TryBind()) { Off(NativeEffects.Why ?? "the effects channel is unavailable"); return false; }
			return true;
		}

		private static void OnPreDraw(GameTime gameTime)
		{
			_frame++;
			DrawsMeleeShields = false;
			NpcSleepFx.Drawn = false;
			if (!ShouldDraw(out EngineConfig cfg))
				return;
			GraphicsDevice gd = Main.instance.GraphicsDevice;
			RenderTargetBinding[] prevRt = gd.GetRenderTargets();
			BlendState pb = gd.BlendState;
			DepthStencilState pd = gd.DepthStencilState;
			RasterizerState pr = gd.RasterizerState;
			SamplerState ps0 = gd.SamplerStates[0], ps1 = gd.SamplerStates[1];
			Viewport pv = gd.Viewport;
			long t0 = Stopwatch.GetTimestamp();
			try
			{
				string dir = EnsureAssets(gd, cfg);
				KirbyPreloadHost.Arm(gd, dir);
				if (!_assets.RootExists) { Off($"no converted effect banks in {_assets.Root} (run tools/model_convert --effects <files_dir> <ModelsDir>\\effects)"); return; }
				_assets.UploadReady();
				_fx ??= EffectsShader.Create(gd);
				if (!ReadFrame()) return;
				DrawsMeleeShields = _assets.Bank("EfCoData")?.Exists == true;
				// Integration (wave 1, docs/RENDER_BUGS.md E1): the zoom of THIS draw's camera (FighterRenderer.OnPreDraw prepared it),
				// not GameViewMatrix's, which is the previous draw's while Melee's camera zooms.
				global::MeleeTerraria.Common.Camera.MeleeCameraSystem.DrawCamera(out _, out _, out double fxCamZoom);
				float zoom = (float)fxCamZoom;
				if (!(zoom > 0.1f) || !float.IsFinite(zoom)) zoom = 1f;
				for (int layer = 0; layer < 2; layer++)
					if (!RenderLayer(gd, layer, MeleeUnits.ToPixels * zoom, zoom))
						DrawsMeleeShields = false;   // no memory for this layer now: FighterDrawLayer.DrawStandInShields draws its plain disc instead
				NpcSleepFx.Drawn = _npcSleepReady;
			}
			catch (Exception e)
			{
				_failed = true;
				DrawsMeleeShields = false;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Error("[fx] effects renderer failure: Melee effects are off until the mod reloads (the fighters are not affected): " + e);
			}
			finally
			{
				gd.SetRenderTargets(prevRt);
				gd.BlendState = pb; gd.DepthStencilState = pd; gd.RasterizerState = pr;
				gd.SamplerStates[0] = ps0; gd.SamplerStates[1] = ps1;
				gd.Viewport = pv;
			}
			double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
			_statN++; _sumMs += ms; _maxMs = Math.Max(_maxMs, ms);
			_maxParticles = Math.Max(_maxParticles, Frame.ParticleCount);
			_maxModels = Math.Max(_maxModels, Frame.ModelCount);
			if (!_loggedFirst && (Frame.ParticleCount > 0 || Frame.ModelCount > 0))
			{
				_loggedFirst = true;
				Log($"first effects frame: {Frame.ParticleCount} particles, {Frame.ModelCount} effect models, {ms:F2} ms (loading included), banks {Frame.BankStems.Count}");
			}
			if (_statN >= 600)
			{
				Log($"600 frames: render {_sumMs / _statN:F3} ms mean, {_maxMs:F2} ms max; up to {_maxParticles} particles and {_maxModels} effect models; textures loaded {_assets?.Loaded}, missing {_assets?.Missing}");
				_statN = 0; _sumMs = _maxMs = 0; _maxParticles = _maxModels = 0;
			}
		}

		/// <summary>This frame's records from the DLL (pure reads). False when nothing is to be drawn.</summary>
		private static bool ReadFrame()
		{
			int nb = NativeEffects.ReadBanks(Banks);
			if (nb < 0) { Off("mtb_read_fx_banks returned " + MeleeCore.Describe(nb)); return false; }
			BankNames.Update(Banks, Math.Min(nb, Banks.Length), Frame.BankStems);
			// Queue each loaded bank once. First use can still load individual files immediately.
			// kirby-preload: the copy banks are not in that list until the first inhale (the DLL loads them in
			// ftKb_SpecialN_800EED50). One transition warms them with EfKbData, once per _assets, including when Kirby was
			// created before this cache existed. Later frames hit the gate and load nothing.
			Preload("EfCoData");
			bool kirbyBase = false;
			for (int i = 0; i < Math.Min(nb, Banks.Length); i++)
				if ((Banks[i].Flags & NativeEffects.BLoaded) != 0)
				{
					string stem = BankNames[i];
					Preload(stem);
					if (stem == KirbyPreload.BaseBank) kirbyBase = true;
				}
			KirbyPreloadHooks.Draw(KirbyPreload.Active, _assets, kirbyBase, kirbyBase, false, false, KirbyPreloadHost.Instance);

			int np = NativeEffects.ReadParticles(Frame.Particles);
			if (np < 0) { Off("mtb_read_particles returned " + MeleeCore.Describe(np)); return false; }
			if (np > Frame.Particles.Length && Frame.Particles.Length < NativeEffects.MaxOrdered)
			{
				Frame.Particles = new MtbParticle[Math.Min(NativeEffects.MaxOrdered, np + 256)];
				np = NativeEffects.ReadParticles(Frame.Particles);
				if (np < 0) return false;
			}
			Frame.ParticleCount = Math.Min(np, Frame.Particles.Length);
			// Integration (wave 1, docs/VERIFY_effects_impl.md H2): particle link 1 (gx link 8, the stock icons' effects of
			// ifstock.c) is drawn in Melee by the HUD's camera (ifall.c createCamera, gxlink_prios 0xD00), never by the game
			// camera (camera.c fn_800301D0: gx links 0, 3 and 7). It is not part of the world view: not drawn here.
			for (int i = 0; i < Frame.ParticleCount; i++)
				if ((Frame.Particles[i].Acmp >> 24) == 1)
					Frame.Particles[i].Flags &= ~NativeEffects.PDrawn;
			AppendNpcSleep();

			int ne = NativeEffects.ReadEffects(_effects);
			if (ne < 0) { Off("mtb_read_effects returned " + MeleeCore.Describe(ne)); return false; }
			if (ne > _effects.Length) { _effects = new MtbEffect[ne + 32]; ne = NativeEffects.ReadEffects(_effects); if (ne < 0) return false; }
			int used = 0;
			KoBlasts.BeginFrame();
			for (int i = 0; i < Math.Min(ne, _effects.Length); i++)
			{
				MtbEffect e = _effects[i];
				if (e.Bank < 0 || e.Model < 0) continue;   // no geometry: nothing to draw
				FxModelInstance mi = Frame.ModelSlot(used);
				mi.Effect = e;
				int n = NativeEffects.ReadEffectPose(e.Uid, mi.Pose);
				if (n > mi.Pose.Length) { mi.Pose = new byte[n + 1024]; n = NativeEffects.ReadEffectPose(e.Uid, mi.Pose); }
				if (n < 80) continue;
				mi.PoseLength = n;
				if (Frame.BankStems.TryGetValue(e.Bank, out string kstem) && global::MeleeTerraria.Common.Camera.BlastZoneView.IsKoBlast(kstem, e.Model))
					PlaceKoBlast(mi);
				int nm = NativeEffects.ReadEffectMaterial(e.Uid, mi.Materials);
				if (nm > mi.Materials.Length) { mi.Materials = new MtbFxMaterial[nm + 8]; nm = NativeEffects.ReadEffectMaterial(e.Uid, mi.Materials); }
				if (nm < 0) continue;
				mi.MaterialCount = Math.Min(nm, mi.Materials.Length);
				// agent:renderer-2 (MTB v2.21): an RBILLBOARD joint turns by its own rotate.z (displayfunc.c mkRBillBoardMtx)
				mi.DrawLength = 0;
				if (NativeDrawState.Available && Frame.BankStems.TryGetValue(e.Bank, out string dstem) && _assets?.Bank(dstem)?.Model(e.Model) is FxModel dm && dm.AnyRBillboard)
				{
					int dn = NativeDrawState.Read(NativeDrawState.SourceEffect, e.Uid, -1, mi.Draw, mi.Draw.Length);
					if (dn > mi.Draw.Length) { mi.Draw = new byte[dn + 1024]; dn = NativeDrawState.Read(NativeDrawState.SourceEffect, e.Uid, -1, mi.Draw, mi.Draw.Length); }
					if (dn > 0 && dn <= mi.Draw.Length) mi.DrawLength = dn;
				}
				used++;
			}
			KoBlasts.EndFrame();
			// Effect models in their gx link's draw order (gx_link << 16 | position).
			Frame.Models.Sort(0, used, OrderComparer);
			Frame.ModelCount = used;
			return true;
		}

		/// <summary>agent:ans-camera (row 44): Melee's blast-zone explosions this world (uid -> offset to the visible edge).</summary>
		private static readonly global::MeleeTerraria.Common.Camera.KoBlastRelocator KoBlasts = new();

		/// <summary>
		/// agent:ans-camera (row 44, the user: "al borde visible tal como las lupas"): with the arena anchor, Melee's blast-zone explosion
		/// (EfCoData model 25 / 26, efSync 0x42B / 0x42C) is moved from the blast line it was spawned on to the edge of the VISIBLE
		/// picture on that side, decided the first frame it shows and then held (BlastZoneView, KoBlastRelocator). Every joint's world
		/// translation of its pose snapshot moves by the same offset, so the draw and the render target's bounds follow. The camera cap
		/// (MeleeCameraSystem) keeps the blast line at or beyond that edge, so the explosion only moves inwards.
		/// </summary>
		private static void PlaceKoBlast(FxModelInstance mi)
		{
			EngineSession s = EngineDriver.Session;
			int hs = BitConverter.ToInt32(mi.Pose, 8), nj = BitConverter.ToInt32(mi.Pose, 36);
			if (s?.Mesh == null || hs < 80 || nj <= 0 || hs + nj * 64 > mi.PoseLength)
				return;
			float rx = BitConverter.ToSingle(mi.Pose, hs + 12), ry = BitConverter.ToSingle(mi.Pose, hs + 28);
			var c = global::MeleeTerraria.Common.Camera.ViewportContract.Current;
			Rectangle blast = default;
			bool can = global::MeleeTerraria.Common.Modes.MeleeModes.AnchorActive && global::MeleeTerraria.Common.Camera.ViewportContract.Published
			           && c.Valid && c.Active && c.OriginPxX == s.Mesh.OriginPxX && c.OriginPxY == s.Mesh.OriginPxY
			           && global::MeleeTerraria.Common.Modes.MeleeModes.TryAnchorBox(0x97, 0x98, out blast);
			float bl = 0f, br = 0f, bb = 0f, bt = 0f, vl = 0f, vr = 0f, vb = 0f, vt = 0f;
			if (can)
			{
				bl = (blast.Left - s.Mesh.OriginPxX) / MeleeUnits.ToPixels;
				br = (blast.Right - s.Mesh.OriginPxX) / MeleeUnits.ToPixels;
				bt = (s.Mesh.OriginPxY - blast.Top) / MeleeUnits.ToPixels;
				bb = (s.Mesh.OriginPxY - blast.Bottom) / MeleeUnits.ToPixels;
				c.VisibleUnits(out vl, out vr, out vb, out vt);
			}
			int moved = KoBlasts.Moved;
			if (!KoBlasts.Offset(mi.Effect.Uid, mi.Effect.Lifetime, rx, ry, can, bl, br, bb, bt, vl, vr, vb, vt, out float dx, out float dy))
				return;
			if (KoBlasts.Moved != moved)
				Log($"blast-zone explosion (EfCoData m{mi.Effect.Model}, slot {mi.Effect.OwnerSlot}) moved from ({rx:F1}, {ry:F1}) to the visible edge by ({dx:F1}, {dy:F1}) units");
			for (int j = 0; j < nj; j++)
			{
				int o = hs + j * 64;
				WriteSingle(mi.Pose, o + 12, BitConverter.ToSingle(mi.Pose, o + 12) + dx);
				WriteSingle(mi.Pose, o + 28, BitConverter.ToSingle(mi.Pose, o + 28) + dy);
			}
		}

		private static void WriteSingle(byte[] b, int offset, float v)
		{
			BitConverter.TryWriteBytes(new Span<byte>(b, offset, 4), v);
		}

		/// <summary>
		/// U14: the sleep effect over every NPC that Jigglypuff's Sing put to sleep (NpcStunned.SleepFx), appended to the
		/// engine's own particles as the records the painter already draws (NpcSleepParticles). The engine cannot spawn an
		/// effect for something that is not a fighter. Nothing is appended until combat.json carries a complete sleep recipe
		/// and the converted effect bank has that recipe's texture. NpcSleepFx.Drawn records that the frame was painted.
		/// Nothing draws a Terraria status icon over the NPC in either case (row 78, round 2).
		/// </summary>
		private static bool _sleepNote;

		private static void AppendNpcSleep()
		{
			_npcSleepReady = false;
			CombatDiscData.Ensure(TerrasmashLocations.DataRoot());
			if (CombatDiscData.Missing)
				FirstRunNotice.ShowSetup(CombatDiscData.MissingPath);
			else if (CombatDiscData.SleepIncomplete && !_sleepNote)
			{
				_sleepNote = true;
				Log("sleep Z over NPCs is off: combat.json has no complete sleep recipe");
			}
			if (!NpcSleepFx.Ready)
				return;
			FxBankAssets co = _assets?.Bank("EfCoData");
			int bank = -1;
			foreach (var kv in Frame.BankStems)
				if (kv.Value == "EfCoData") { bank = kv.Key; break; }
			EngineSession s = EngineDriver.Session;
			if (bank < 0 || co == null || !co.Exists || s?.Mesh == null)
				return;
			float ox = s.Mesh.OriginPxX, oy = s.Mesh.OriginPxY;
			int n = Frame.ParticleCount;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				if (!npc.active || !npc.TryGetGlobalNPC(out NpcStunned st) || st.SleepFx is not { Alive: true } fx)
					continue;
				// Do not force a synchronous texture load when no NPC needs the effect.
				if (!_npcSleepReady)
				{
					if (co.Particle(NpcSleepFx.TexGroup, NpcSleepFx.TexPose, NpcSleepFx.TexPalette) == null) return;
					_npcSleepReady = true;
				}
				if (n + fx.Count > Frame.Particles.Length)
					Array.Resize(ref Frame.Particles, n + fx.Count + 256);
				for (int k = 0; k < fx.Count; k++)
					Frame.Particles[n++] = NpcSleepParticles.Make(fx.Get(k), ox, oy, bank);
			}
			Frame.ParticleCount = n;
		}

		/// <summary>The effects cache KirbyPreload remembers. A new instance (the folder changed, or this was disposed) is not that one.</summary>
		internal static object AssetsIdentity => _assets;

		/// <summary>kirby-preload: one copy bank through the same Preload the loaded-bank pass uses (shared cache).</summary>
		internal static void WarmCopyBank(string stem) => Preload(stem);

		private static void Preload(string stem) => _assets?.Bank(stem)?.Preload();

		private static readonly System.Collections.Generic.Comparer<FxModelInstance> OrderComparer =
			System.Collections.Generic.Comparer<FxModelInstance>.Create((a, b) => a.Effect.Order.CompareTo(b.Effect.Order));

		/// <summary>Draws one layer into its view's render target, sized to what it holds (clipped to the visible screen). False: the video memory did not give one.</summary>
		private static bool RenderLayer(GraphicsDevice gd, int layer, float density, float zoom)
		{
			EffectsView v = Views[layer];
			if (!EffectsPainter.Bounds(Frame, _assets, layer, out Vector4 box)) return true;
			// Clip to the visible world (plus a quarter screen): a fireball far away does not make a huge target.
			EngineSession s = EngineDriver.Session;
			float ox = s.Mesh.OriginPxX, oy = s.Mesh.OriginPxY;
			float vwU = Main.screenWidth / zoom / MeleeUnits.ToPixels, vhU = Main.screenHeight / zoom / MeleeUnits.ToPixels;
			float vcx = TileCollision.PxToUnitsX(Main.screenPosition.X + Main.screenWidth * 0.5f, (int)ox);
			float vcy = TileCollision.PxToUnitsY(Main.screenPosition.Y + Main.screenHeight * 0.5f, (int)oy);
			box.X = Math.Max(box.X, vcx - vwU * 0.75f); box.Z = Math.Min(box.Z, vcx + vwU * 0.75f);
			box.Y = Math.Max(box.Y, vcy - vhU * 0.75f); box.W = Math.Min(box.W, vcy + vhU * 0.75f);
			if (box.X >= box.Z || box.Y >= box.W) return true;
			float hw = (box.Z - box.X) * 0.5f + MarginUnits, hh = (box.W - box.Y) * 0.5f + MarginUnits;
			int max = EffectsTargetSize.Max(gd.GraphicsProfile == GraphicsProfile.HiDef);
			bool ready = v.Target.Prepare(gd, hw, hh, density, max, Environment.TickCount64, NewTarget, out float scale);
			if (v.Target.TakeRefusal() is { } refusal)
				Log($"no video memory for an effects target of {refusal}; " + (ready ? $"drawn at {v.Rt.Width}x{v.Rt.Height}, scale {scale}" : "this layer is not drawn") + $", the full size is tried again in {EffectsTarget<RenderTarget2D>.RetryMs / 1000} s");
			if (!ready) return false;
			density *= scale;
			v.CxU = MathF.Round((box.X + box.Z) * 0.5f * density) / density;
			v.CyU = MathF.Round((box.Y + box.W) * 0.5f * density) / density;
			v.DrawScale = 1f / (zoom * scale);
			v.World = EngineDriver.UnitsToWorld(v.CxU, v.CyU);
			gd.SetRenderTarget(v.Rt);
			gd.Viewport = new Viewport(0, 0, v.Rt.Width, v.Rt.Height);
			gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
			v.Stats = EffectsPainter.DrawLayer(gd, _fx, Frame, _assets, layer, v.CxU, v.CyU, v.Rt.Width / density, v.Rt.Height / density);
			v.Frame = _frame;
			return true;
		}

		/// <summary>
		/// THE HOOK (FighterDrawLayer.Draw): layer 0 before the fighters, layer 1 after them. Paints this frame's effects
		/// render target centred on its own centre at scale 1/zoom (one texel = one screen pixel unless EffectsTargetSize had to scale it), Color.White: Melee's effects
		/// carry their own light. The target holds premultiplied colour, which Terraria's premultiplied alpha blend expects.
		/// </summary>
		public static void DrawLayer(ref PlayerDrawSet drawInfo, int layer)
		{
			if (drawInfo.shadow != 0f || layer < 0 || layer > 1) return;
			EffectsView v = Views[layer];
			if (v.Frame != _frame || v.Rt == null || v.Rt.IsDisposed) return;
			Vector2 p = v.World - Main.screenPosition;
			drawInfo.DrawDataCache.Add(new DrawData(v.Rt, p, null, Color.White, 0f, new Vector2(v.Rt.Width * 0.5f, v.Rt.Height * 0.5f), v.DrawScale, SpriteEffects.None));
		}
	}
}
