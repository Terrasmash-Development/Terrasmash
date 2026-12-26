// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>One render target with what was drawn into it this frame (a fighter slot, or a detached item).</summary>
	public sealed class RenderView
	{
		public RenderTarget2D Rt, Low;
		public int Slot = -1;
		public uint ItemUid;
		public int ItemKind;
		public NativeHostView.Box BodyBounds;
		public bool HasBodyBounds;
		public float CxU, CyU;          // centre of the RT in Melee world units (Y up)
		public float DrawScale = 1f;    // 1 / zoom: one RT texel = one screen pixel
		public long Frame = -1;
		public int SessionSpawn = -1;   // EngineSession.Spawns when drawn (diagnostics)
		public Vector2 World;           // the RT centre in world pixels when drawn: a held view stays where the fighter was
		public long DrawnFrame = -1;    // the last frame the RT was really drawn (an Empty frame keeps the old image)
		public bool Empty;              // the engine says "not drawn" (MTB_PH_DRAWN clear): draw nothing
		public int Meshes, Tris, NearItems;
		public string Tag;
		public string LightInfo;        // capture frames only: the lights it was drawn with
	}

	/// <summary>
	/// PART 2 of docs/RENDERER_3D.md: the user's own Melee models drawn inside Terraria, posed by the native engine.
	///
	/// Hook: Main.OnPreDraw, at the start of Main.Draw, so every RenderTarget2D is drawn OUTSIDE any SpriteBatch;
	/// FighterDrawLayer then paints each RT as one texture (scale 1/zoom). Per frame and per fighter slot:
	/// mtb_read_pose(WORLD) -> skin matrices S = W[j] * IBM[j] (W used AS IS, IBM from the .mtbm, mapping by
	/// model_index; INSERTED DObjs skipped; METAL DObjs are not in the body file (model_index -1), so a metal fighter
	/// keeps its last non-metal meshes and MetalLook tints them; only VISIBLE ones, only if the fighter is DRAWN) -> CPU skinning
	/// (up to 8 influences; SkinnedEffect is out: 72 bones max) -> BasicEffect (texture x diffuse light: Melee's ambient +
	/// key, tinted and turned by Terraria's light around the fighter per EngineConfig.Lighting: FighterLighting,
	/// RENDERER_3D.md, lighting section) into an RT with Depth24. Materials (docs/FIGHTERS_3D.md): unlit meshes
	/// (no RENDER_DIFFUSE: Mr. Game &amp; Watch) are flat; vertex colour only with RENDER_VERTEX; translucent (XLU) meshes
	/// after the opaque ones; reflection maps sphere-mapped; extra textures as extra passes (MtbmLayer). Items with a
	/// model go through mtb_read_item_pose into their owner's RT, or into their own RT when they fly away. Device state is
	/// saved and restored around everything.
	/// When the 3D fighter cannot be shown at all (multiplayer, the native engine off or given up, no model, the renderer
	/// failed, the pose keeps failing: UnavailableReason) the player is drawn as the normal Terraria player and the chat
	/// says why, once (ShowsFighter). A frame without a view in between (a re-creation) re-draws the last view for a few
	/// frames; there is no sprite fallback any more (docs/FIGHTERS_3D.md sections 7 and 11).
	/// </summary>
	public class FighterRenderer : ModSystem
	{
		/// <summary>Internal FighterKind (fp->kind, MtbFighterState.FighterKind) -> two-letter code of Pl??Nr.dat.</summary>
		public static readonly string[] CodeByFighterKind =
		{
			"Mr", "Fx", "Ca", "Dk", "Kb", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Nn", "Pk", "Ss",
			"Ys", "Pr", "Mt", "Lg", "Ms", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw", "Gn", "Fe",
		};

		/// <summary>
		/// Item poses. melee_core.dll pose v1.1 reads are PURE (docs/RENDERER_3D.md "Pose pura"): the matrices and the draw-time
		/// visibility are replayed in a private block of the DLL, bit-identical to HSD_JObjSetupMatrix, and nothing of the engine
		/// is written (measured with the engine's memory write-protected during every read: 0 writes in 180,578 reads of the 26
		/// fighters and every item of their recordings, Link's boomerang included). So there is no allow-list any more, and the
		/// snapshot header says which article an item is (art_source / art_index / art_owner_kind): no guessing either.
		/// With a DLL whose reads are not pure (no v1.1 header) items are not read at all.
		/// PoseUnsafeItemKinds is the second net: if an item read ever moves the engine's arena, that kind is never read again.
		/// </summary>
		private static readonly HashSet<int> PoseUnsafeItemKinds = new();
		private static uint _arenaRef;

		private const float ViewMarginUnits = 1.5f;
		private const float NearItemUnits = 30f;
		private const int MaxItemViews = 16;
		/// <summary>ReadPose: the DLL answered, but with a header this host does not know (not a DLL error code).</summary>
		private const int PoseUnknownHeader = -1000;

		private static bool _hooked, _failed, _loggedFirst, _loggedNoPose;
		private static BasicEffect _fx;
		private static SpriteBatch _sb;
		// agent:renderer-2: ModelPainter's GPU objects (samplers, the passes' blend states, PE blends, ModelTev's shader).
		private static ModelPaintContext _paint;
		private static BlendState _blendOver;
		// MTB v2.21 (NativeDrawState): the draw state of the snapshot in _pose (DrawState: MatAnim'ed materials, rotate.z).
		private static byte[] _draw = new byte[16 * 1024];
		private static bool _drawLogged, _drawUnsafe;
		private static Vector3 _unlitTint = Vector3.One;
		private static readonly Dictionary<string, MtbmModel> Bodies = new();
		private static readonly Dictionary<string, MtbmModel[]> Articles = new();
		private static readonly Dictionary<long, int> ArticleForKind = new();
		private static readonly HashSet<string> Warned = new();
		private static readonly RenderView[] FighterViews = new RenderView[4];
		private static readonly List<RenderView> ItemViews = new();
		private static int _itemViewsUsed;
		private static byte[] _pose = new byte[64 * 1024];
		private static float[] _s = new float[12 * 256];
		private static readonly float[] _bbW = new float[12], _bbP = new float[12], _bbD = new float[12];
		private static bool[] _vis = new bool[512];
		private static readonly List<bool[]> NearVis = new();
		private static readonly List<MtbmModel> NearModels = new();
		// Parallel to NearModels. True only for a classified emissive article mesh. Accessories, links and Nana stay false.
		// Healing slots are retained by the emissive draw plan; each model is drawn once per pass.
		private static readonly List<bool> NearEmissive = new();
		// Parallel to NearModels. True when that near model is drawn with the metal tint (a parts copy with no _metal file, or the hat).
		private static readonly List<bool> NearMetal = new();
		private static readonly List<(uint Uid, int Kind, int Msid, MtbmModel Art)> FarItems = new();
		private static readonly NearDrawFrame _nearFrame = new();
		// agent:grapple-links (MTB v2.19, NativeAccessory): the accessory and the chain links, docs/ARTICLES_MODELS.md
		// "Rayo de agarre completo". LinkModels: "<code>/<file>" -> model (null = not converted); LinkPool: drawable copies.
		private static readonly Dictionary<string, MtbmModel> LinkModels = new();
		private static readonly Dictionary<MtbmModel, List<MtbmModel>> LinkPool = new();
		private static readonly Dictionary<MtbmModel, int> LinkPoolUsed = new();
		private static readonly Dictionary<MtbmModel, InstanceMap> InstanceMaps = new();
		private static float[] _iw = new float[12 * 256], _ip = new float[12 * 256];
		private static bool[] _ihw = new bool[256], _ihp = new bool[256];
		private static bool _accessoryUnsafe;
		private static readonly int[] ChainItemKinds = { 62, 63, 96, 97, 102, 113 };   // ItemKind: hookshots, grapple, chain, yo-yo, belay
		private static long _frame;
		// g23: one slot's draw failure backs off that slot only. _failed stays the device kill (and the arena kill).
		// The wait, the warn key and the "this slot only" line live in SlotFault (the kbcopy host mutates that file).
		private static readonly SlotFault.Fault[] _fault = new SlotFault.Fault[MeleeCore.MaxSlots];
		private static readonly MetalLook.Memory _metalMem = new();
		private static readonly MetalLook.Memory _nanaMetal = new();
		private static string _drawingModel;
		private static long _setupUntil;
		private static int _setupWait;

		// oracle: timing, device state, captures, pose read failures
		private static long _lastTs, _skinTicks;
		private static int _statN, _stateOk, _stateBad, _maxViews, _maxFighters, _poseFailures;
		private static double _sumRender, _maxRender, _sumDt, _maxDt, _sumSkin;
		private static string _capDir, _capLabel, _compositePath;

		public static bool HasLiveViews { get; private set; }

		// When the 3D fighter cannot be shown, the Terraria player is: the reason, said once per reason and world.
		private static readonly HashSet<string> Notified = new();
		private static string _missingModel;       // set when the current fighter's model cannot be loaded

		/// <summary>One wording for "no model" (preload and draw say the same, so the chat notice is said once).</summary>
		private static string MissingModelReason(string code)
		{
			string who = code;
			foreach (MeleeRoster.Entry e in MeleeRoster.All)
				if (e.Code == code) { who = e.Display; break; }
			if (code == "Nn") who = "Nana";
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(ModContent.GetInstance<EngineConfig>()?.ModelsDir);
			if (global::MeleeTerraria.Common.Configs.FirstRunNotice.ShowSetup(dir))
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[3d] no model for " + who + " (" + code + ") under " + dir);
			return global::MeleeTerraria.Common.Configs.FirstRunNotice.SetupSentence(dir);
		}
		/// <summary>
		/// Frames in a row in which the local fighter was expected in 3D (ShowsFighter) but no view was drawn, and why.
		/// Below HoldFrames the last view is re-drawn; at HoldFrames it becomes an UnavailableReason (the Terraria player,
		/// with the chat notice). The hold accepts HoldMargin more frames than that, so draws and updates that do not
		/// pair 1:1 can never leave a frame without a body.
		/// </summary>
		private static int _noViewStreak;
		private static string _noViewWhy;
		public const int HoldFrames = 20, HoldMargin = 5;

		// ShowsFighter is decided once per game tick and player (FrameEffects in the update, then the draw layers and
		// FighterBuffVisuals in the draw): the body is never hidden by one and the fighter skipped by the other.
		private static readonly long[] ShowTick = NewTicks();
		private static readonly bool[] ShowValue = new bool[256];
		private static readonly HashSet<string> HostLogged = new();

		private static long[] NewTicks() { var a = new long[256]; Array.Fill(a, long.MinValue); return a; }

		internal static void ReleaseLocal()
		{
			Array.Fill(ShowTick, long.MinValue);
			if (FighterViews[0] != null)
			{
				FighterViews[0].Frame = FighterViews[0].DrawnFrame = -1;
				FighterViews[0].HasBodyBounds = false;
			}
		}

		internal static void ReleaseFighter()
		{
			Array.Fill(ShowTick, long.MinValue);
			_noViewStreak = 0;
			HasLiveViews = false;
			_itemViewsUsed = 0;
			foreach (RenderView v in FighterViews)
				if (v != null) { v.Frame = v.DrawnFrame = -1; v.HasBodyBounds = false; }
			_metalMem.Clear(); _nanaMetal.Clear();
			Array.Clear(_fault, 0, _fault.Length);
			_setupUntil = _setupWait = 0;
		}

		/// <summary>
		/// True between Main.OnPreDraw and Main.OnPostDraw. Main.DoUpdateInWorld adds 1 to GameUpdateCount AFTER updating the
		/// players, so a draw sees the tick that just ran as GameUpdateCount - 1: the draw reads the decision FrameEffects took
		/// in that tick (docs/VERIFY_fighters_3d.md T.2 a: one frame without a body on the mount / teleport tick).
		/// </summary>
		private static bool _inDraw;

		// Why a fighter slot has no 3D view this frame (the 3D model is the only fighter renderer: no sprite fallback).
		private static readonly string[] NoViewReason = new string[4];
		private static readonly long[] NoViewFrame = { -1, -1, -1, -1 };
		private static int _noViewFrames;

		// Nana (Ice Climbers): the pose of a slot's partner fighter comes from mtb_read_pose_sub (MTB v2.8, bound by name in
		// NativeNana; docs/FIGHTERS_3D.md "Nana: implementación"). A DLL without it: Popo is drawn alone, logged once and said
		// once in the chat. Near Popo she shares his view (one depth buffer, as in Melee); farther away she gets a view of
		// her own, like a flying item, with her own smoothed light.
		private static bool _poseSubLogged;
		private const float NearPartnerUnits = 20f;   // per axis, between the two boxes' centres
		private static readonly bool[][] PartnerVis = new bool[4][];
		private static readonly FighterLighting.State[] PartnerLightStates = { new(), new(), new(), new() };

		/// <summary>LAB ONLY (LabScript, MELEE_LAB_LIGHT): forces the lighting mode. Null = EngineConfig.Lighting.</summary>
		public static EngineConfig.LightingKind? LabLightingOverride;
		private static readonly FighterLighting.State[] LightStates = { new(), new(), new(), new() };
		private static readonly FighterLighting.State[] SheetLightStates = { new(), new() };
		private static readonly FighterLighting.State ItemLight = new();
		private static EngineConfig.LightingKind _lightMode = EngineConfig.LightingKind.Mixed;
		private static float _lightFloor = 0.3f;

		/// <summary>
		/// LAB ONLY: MELEE_LAB_NO3D=1 turns the 3D drawing off for the whole run (no pose is read, no fighter is
		/// drawn), so a lab run WITHOUT drawing can be compared field by field with one WITH drawing (docs/FIGHTERS_3D.md).
		/// It needs MELEE_LAB=1 and MELEE_LAB_ROOT pointing at the lab folder, like every lab switch: never the user's game.
		/// Read once per process.
		/// </summary>
		private static bool? _labNo3D;

		/// <summary>
		/// LAB ONLY: MELEE_LAB_HIDE_MODELS=Pe,Kb makes those model codes count as missing (the "no model" path, tested
		/// without touching any file). Same lab conditions as MELEE_LAB_NO3D. Read once per process.
		/// </summary>
		private static HashSet<string> _labHidden;

		private static bool LabHiddenModel(string code)
		{
			if (_labHidden == null)
			{
				_labHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				try
				{
					string spec = Environment.GetEnvironmentVariable("MELEE_LAB_HIDE_MODELS");
					if (!string.IsNullOrWhiteSpace(spec)
					    && string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal)
					    && global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath)))
						foreach (string c in spec.Split(',', StringSplitOptions.RemoveEmptyEntries)) _labHidden.Add(c.Trim());
				}
				catch { _labHidden.Clear(); }
				if (_labHidden.Count > 0) Log($"lab: models treated as missing (MELEE_LAB_HIDE_MODELS): {string.Join(",", _labHidden)}");
			}
			return _labHidden.Contains(code);
		}

		private static bool LabNo3D
		{
			get
			{
				if (_labNo3D.HasValue)
					return _labNo3D.Value;
				bool on = false;
				try
				{
					on = string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB"), "1", StringComparison.Ordinal)
					     && string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB_NO3D"), "1", StringComparison.Ordinal)
					     && global::MeleeTerraria.Common.Debug.LabPaths.IsLabSaveDir(Path.GetFullPath(Main.SavePath));
				}
				catch { on = false; }
				_labNo3D = on;
				if (on) Log("lab reference run (MELEE_LAB_NO3D=1): 3D drawing is off, no pose is read, no fighter is drawn");
				return on;
			}
		}

		// "No Terraria effects for now" (the user). Some buffs act inside Terraria's player renderer BEFORE or AROUND the
		// layers, so FighterDrawLayer and FighterBuffVisuals cannot stop them (lab, pass 1 and 2):
		//   - stoned: the renderer draws Terraria's stone statue INSTEAD of the player (the statue in place of Mario/Link);
		//   - invis: Player.ShouldNotDraw skips the player's draw;
		//   - poisoned, electrified, onFire... : the draw setup spawns their dust (sparks, flames, bubbles) around the
		//     player and tints it (the sparks over Mario in pass 2).
		// For a fighter in Melee mode these flags are cleared during Main.Draw only (OnPreDraw) and put back at its end
		// (OnPostDraw). Player.Update has already used them (damage over time, movement) and recomputes them every tick
		// (ResetEffects + UpdateBuffs), so gameplay sees exactly what it saw before: this is drawing only. Looked up by
		// name (reflection): a name this tModLoader does not have is logged once, never a crash.
		private static readonly string[] DrawOnlyFlagNames =
		{
			"invis", "stoned", "poisoned", "venom", "onFire", "onFire2", "onFire3", "onFrostBurn", "onFrostBurn2", "ichor",
			"burned", "electrified", "dripping", "drippingSlime", "drippingSparkleSlime", "witheredArmor", "witheredWeapon",
			"stinky", "bleed",
		};
		private static System.Reflection.FieldInfo[] _drawOnlyFlags;
		private static readonly List<(Player P, bool[] Was)> HiddenDrawFlags = new();
		private static bool _loggedDrawFlags;

		private static System.Reflection.FieldInfo[] DrawOnlyFlags()
		{
			if (_drawOnlyFlags != null)
				return _drawOnlyFlags;
			var found = new List<System.Reflection.FieldInfo>();
			var missing = new List<string>();
			foreach (string n in DrawOnlyFlagNames)
			{
				var f = typeof(Player).GetField(n, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
				if (f != null && f.FieldType == typeof(bool)) found.Add(f); else missing.Add(n);
			}
			_drawOnlyFlags = found.ToArray();
			Log($"[light] buff flags cleared only while the fighter is drawn: {string.Join(",", found.ConvertAll(f => f.Name))}; " +
			    $"missing: {(missing.Count == 0 ? "none" : string.Join(",", missing))}");
			return _drawOnlyFlags;
		}

		private static void HideBuffDrawFlags()
		{
			HiddenDrawFlags.Clear();
			if (Main.gameMenu || Main.dedServ)
				return;
			System.Reflection.FieldInfo[] flags = DrawOnlyFlags();
			for (int i = 0; i < Main.maxPlayers; i++)
			{
				Player p = Main.player[i];
				if (p == null || !p.active || !ShowsFighter(p))
					continue;
				bool[] was = null;
				for (int k = 0; k < flags.Length; k++)
				{
					if (!(bool)flags[k].GetValue(p))
						continue;
					was ??= new bool[flags.Length];
					was[k] = true;
					flags[k].SetValue(p, false);
				}
				if (was == null)
					continue;
				HiddenDrawFlags.Add((p, was));
				if (!_loggedDrawFlags)
				{
					_loggedDrawFlags = true;
					var on = new List<string>();
					for (int k = 0; k < flags.Length; k++) if (was[k]) on.Add(flags[k].Name);
					Log($"[light] fighter {p.name} has {string.Join(",", on)}: cleared only while drawing");
				}
			}
		}

		private static void RestoreBuffDrawFlags()
		{
			System.Reflection.FieldInfo[] flags = _drawOnlyFlags;
			foreach (var (p, was) in HiddenDrawFlags)
				for (int k = 0; k < was.Length; k++)
					if (was[k]) flags[k].SetValue(p, true);
			HiddenDrawFlags.Clear();
		}

		/// <summary>The lighting mode in force (config, or the lab's override).</summary>
		public static EngineConfig.LightingKind LightMode(EngineConfig cfg)
			=> LabLightingOverride ?? cfg?.Lighting ?? EngineConfig.LightingKind.Melee;

		/// <summary>
		/// The world light as a tint for a 2D image (FighterLighting.SheetTint). Melee: white. slot 0 = the player's
		/// fighter, 1 = the lab rival; each keeps its own smoothing. UNUSED since the sprite-sheet fighter was retired
		/// (FighterDrawLayer, #if LEGACY_SPRITE_SHEETS); kept for that path.
		/// </summary>
		public static Color SheetTint(int slot, Vector2 worldCenter, float halfW, float halfH)
		{
			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			EngineConfig.LightingKind mode = LightMode(cfg);
			if (mode == EngineConfig.LightingKind.Melee || Main.dedServ)
				return Color.White;
			FighterLighting.State st = SheetLightStates[Math.Clamp(slot, 0, SheetLightStates.Length - 1)];
			FighterLighting.Update(st, worldCenter, halfW, halfH, Stopwatch.GetTimestamp());
			return FighterLighting.SheetTint(st, mode, Math.Clamp(cfg?.MinBrightness ?? 0f, 0f, 1f));
		}

		public override void Load()
		{
			if (Main.dedServ)
				return;
			Main.OnPreDraw += OnPreDraw;
			Main.OnPostDraw += OnPostDraw;
			EngineDriver.FighterCreating += Preload;
			EngineDriver.AfterStep += KirbyPreloadHost.AfterStep; // kirby-preload: native hats between steps, not via the hit bridge
			_hooked = true;
		}

		/// <summary>A new world: the "unavailable" notices may be said again.</summary>
		public override void OnWorldLoad()
		{
			Notified.Clear();
			_missingModel = null;
			_noViewStreak = 0;
			Array.Fill(ShowTick, long.MinValue);
			HostLogged.Clear();
			// Warm the OS file cache with every model in the background (a cold first load measured 203 ms).
			WarmModelFiles("world entry");
		}

		/// <summary>An update is never inside a draw (a draw that threw before Main.OnPostDraw leaves the flag set).</summary>
		public override void PreUpdatePlayers() => _inDraw = false;

		public override void Unload()
		{
			if (_hooked)
			{
				Main.OnPreDraw -= OnPreDraw;
				Main.OnPostDraw -= OnPostDraw;
				EngineDriver.FighterCreating -= Preload;
				EngineDriver.AfterStep -= KirbyPreloadHost.AfterStep;
				_hooked = false;
			}
			// GPU objects die on the main thread.
			Main.QueueMainThreadAction(DisposeAll);
		}

		private static void DisposeAll()
		{
			foreach (var v in FighterViews) DisposeView(v);
			foreach (var v in ItemViews) DisposeView(v);
			Array.Clear(FighterViews);
			ItemViews.Clear();
			foreach (var m in Bodies.Values) m?.Dispose();
			foreach (var a in Articles.Values) if (a != null) foreach (var m in a) m?.Dispose();
			Bodies.Clear(); Articles.Clear(); ArticleForKind.Clear();
			ItemsArticles.Release();   // agent:peach-items
			_fx?.Dispose(); _fx = null;
			_sb?.Dispose(); _sb = null;
			_paint?.Dispose(); _paint = null;   // samplers, blend states, PE blends, ModelTev's shader
			_blendOver = null;
			NativeDrawState.Forget(); _drawLogged = false; _drawUnsafe = false;
			NativeNana.Forget(); _poseSubLogged = false;
			DisposeLinkModels(null); NativeAccessory.Forget(); _accessoryUnsafe = false;
			NativeKirbyCopy.Forget(); KirbyCopies.Clear(); KirbyPlain.Clear(); _kirbyCopyUnsafe = _kbPartsSaid = _kbHatPartSaid = false; Array.Clear(_kbHatSaid);   // u09b
			KirbyPreload.Active.Reset();
			KirbyPreloadHost.Forget();
			_metalMem.Clear(); _nanaMetal.Clear();
			Array.Clear(_fault, 0, _fault.Length);
			_setupUntil = _setupWait = 0;
			_failed = false;
		}

		private static void DisposeView(RenderView v)
		{
			if (v == null) return;
			v.Rt?.Dispose(); v.Low?.Dispose(); v.Rt = null; v.Low = null;
		}

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[3d] " + m);

		private static void WarnOnce(string key, string m)
		{
			if (Warned.Add(key)) ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[3d] " + m);
		}

		private static string DescribePoseRc(int rc) => rc == PoseUnknownHeader ? "an unknown pose header (magic/version/sizes)" : MeleeCore.Describe(rc);

		// ---------------------------------------------------------------- public API (FighterDrawLayer, LabScript)

		/// <summary>The view of a fighter slot drawn THIS frame. False: nothing is drawn for it (call ReportNoView).</summary>
		public static bool TryGetFighterView(int slot, out RenderView v)
		{
			v = slot >= 0 && slot < FighterViews.Length ? FighterViews[slot] : null;
			return v != null && v.Frame == _frame && (v.Empty || (v.Rt != null && !v.Rt.IsDisposed));
		}

		public static int ItemViewCount => _itemViewsUsed;

		public static RenderView ItemView(int i) => ItemViews[i];

		/// <summary>LAB: save every view drawn on the next frame as PNG (RT -> PNG inside the game) plus the composed screen.</summary>
		public static void RequestCapture(string dir, string label)
		{
			_capDir = dir;
			_capLabel = label;
		}

		/// <summary>
		/// Null when the 3D Melee fighter can be shown for this player; otherwise why not, in short English. Then the player
		/// is drawn as the normal Terraria player (MeleePlayer.FrameEffects, FighterBuffVisuals and FighterDrawLayer ask
		/// ShowsFighter). DecideShows handles transient gaps and nearby held views.
		/// </summary>
		public static string UnavailableReason(Player p)
		{
			if (Main.netMode != NetmodeID.SinglePlayer)
				return "multiplayer is not supported yet";
			if (!EngineConfig.Enabled)
				return "the Melee engine is off: Engine Config > Use Melee Engine";
			if (p != null && p.whoAmI != Main.myPlayer)
				return "only the local player has a Melee fighter";
			if (EngineDriver.GaveUp)
				return "the Melee engine gave up: " + (EngineDriver.GiveUpReason ?? "see client.log");
			if (LabNo3D)
				return "lab reference run without 3D, MELEE_LAB_NO3D=1";
			if (_failed)
				return "the 3D renderer failed; details in client.log";
			if (MeleeCore.IsLoaded && !MeleeCore.HasPose)
				return "this melee_core.dll cannot give the 3D pose (no mtb_read_pose)";
			if (_missingModel != null)
				return _missingModel;
			if (_noViewStreak >= HoldFrames)
				return "the 3D view could not be drawn: " + (_noViewWhy ?? "no view");
			return null;
		}

		/// <summary>
		/// True: this Melee-mode player is drawn as the 3D fighter (the vanilla body is hidden). False: it is drawn as the
		/// Terraria player: either the fighter is unavailable (UnavailableReason; the chat says why, once per reason and
		/// world) or Terraria owns the player right now (TerrariaOwns: a mount, a grapple, a rope, a bed, death, or a move
		/// the engine has not caught up with yet; silent, it happens all the time). Decided once per game tick and player.
		/// </summary>
		public static bool ShowsFighter(Player p)
		{
			if (p == null || Main.dedServ || Main.gameMenu)
				return false;
			int i = p.whoAmI & 255;
			long tick = _inDraw ? (long)Main.GameUpdateCount - 1 : Main.GameUpdateCount;
			if (ShowTick[i] == tick)
				return ShowValue[i];
			bool show = DecideShows(p);
			ShowTick[i] = tick;
			ShowValue[i] = show;
			return show;
		}

		/// <summary>
		/// The last ShowsFighter answer for this player when it was taken in this game tick or the one before, else false. It
		/// never decides (nothing is cached): for hooks that run in the update BEFORE MeleePlayer.FrameEffects takes this tick's
		/// decision (TerrarianLightGate), where deciding would fix the answer before the tick's movement is done. A fighter
		/// release (ReleaseFighter / ReleaseLocal) clears the cache, so after a switch to the Terrarian this is false at once.
		/// </summary>
		internal static bool ShownLately(Player p)
		{
			if (p == null || Main.dedServ || Main.gameMenu)
				return false;
			int i = p.whoAmI & 255;
			long now = Main.GameUpdateCount;
			return ShowValue[i] && (ShowTick[i] == now || ShowTick[i] == now - 1);
		}

		private static bool DecideShows(Player p)
		{
			if (!p.GetModPlayer<MeleePlayer>().MeleeModeActive)
				return false;
			string why = UnavailableReason(p);
			if (why != null)
			{
				if (p.whoAmI == Main.myPlayer && Notified.Add(why))
				{
					string msg = $"Melee fighter unavailable ({why}): showing the Terraria player";
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[3d] " + msg);
					if (!global::MeleeTerraria.Common.Configs.FirstRunNotice.IsPublishNotice(why))
						Main.NewText(msg, new Color(255, 190, 120));
				}
				return false;
			}
			string owner = TerrariaOwns(p);
			if (owner != null)
			{
				if (HostLogged.Add(owner))
					Log($"Terraria owns the player ({owner}): the Terraria player is shown while it lasts; the engine waits and re-creates the fighter at the feet afterwards");
				return false;
			}
			// Before creation and during Entry, reuse the last view if it is where the player stands,
			// otherwise the Terraria player (after a teleport the old view is somewhere else). Never a frame without a body.
			if (!EngineDriver.Active(p))
				return HeldViewNear(p);
			if (EngineEntering(p) && !HeldViewNear(p))
			{
				if (HostLogged.Add("entry"))
					Log("the engine does not draw a new fighter in its first Entry frames: the Terraria player is shown for them unless the last view is where the player stands");
				return false;
			}
			return true;
		}

		/// <summary>
		/// Why Terraria, not the engine, places this player now, or null. MeleePlayer.HostOwnsMovement (dead, a mount, minecarts
		/// included, a rope or pulley, a bed, a grappling hook: the engine is not stepped) and EngineDriver.HostMovedPlayer
		/// (the player is more than the resync margin away from the engine's fighter: a teleport, a respawn, the KO respawn,
		/// Terraria's physics while the select panel is open; the engine re-creates the fighter on its next tick).
		/// Option A of docs/FIGHTERS_3D.md section 17: the frozen engine pose cannot show riding, sleeping or hanging, so
		/// the Terraria player is drawn, as Terraria animates it.
		/// </summary>
		public static string TerrariaOwns(Player p)
		{
			MeleePlayer mp = p.GetModPlayer<MeleePlayer>();
			if (mp.HostOwnsMovement)
				return p.dead ? "dead" : p.mount.Active ? "a mount" : p.pulley ? "a rope" : p.sleeping.isSleeping ? "a bed"
					: p.grappling[0] >= 0 ? "a grappling hook" : p.sitting.isSitting ? "a chair"
					: p.tongued || p.HasBuff(BuffID.TheTongue) ? "the Wall of Flesh's tongue" : "shimmer";
			if (EngineDriver.HostMovedPlayer(p))
				return "moved outside the engine";
			return null;
		}

		/// <summary>
		/// The last view of a slot when this frame has none: at most HoldFrames + HoldMargin frames old, drawn where it was
		/// (RenderView.World). After HoldFrames the fighter becomes unavailable and the Terraria player is shown, so the
		/// two overlap and no frame is left without a body.
		/// </summary>
		public static bool TryGetHeldFighterView(int slot, out RenderView v)
		{
			v = slot >= 0 && slot < FighterViews.Length ? FighterViews[slot] : null;
			return v != null && v.Rt != null && !v.Rt.IsDisposed && v.DrawnFrame >= 0 && _frame - v.DrawnFrame <= HoldFrames + HoldMargin;
		}

		/// <summary>Melee's Entry action state (ftCo_Entry, libmelee ENTRY).</summary>
		public const int EntryActionState = 322;

		/// <summary>
		/// The engine has just created the fighter: Melee does not draw it in its first Entry frames (measured on 11 fighters
		/// with the lab DLL: exactly 5 frames after every creation, all in action 322, the first drawn frame is already 323).
		/// Happens at world entry, after every resync (a teleport, a respawn) and after a fighter change.
		/// </summary>
		public static bool EngineEntering(Player p)
			=> EngineDriver.Active(p) && EngineDriver.Session != null && EngineDriver.Session.State.ActionState == EntryActionState;

		/// <summary>The last drawn view is still recent and where the player stands (a fighter change in place).</summary>
		private static bool HeldViewNear(Player p)
			=> TryGetHeldFighterView(0, out RenderView v) && Vector2.Distance(v.World, p.Center) <= 64f;

		/// <summary>End of each OnPreDraw: count the frames in a row in which the local fighter was expected but not drawn.</summary>
		private static void UpdateNoViewStreak()
		{
			RenderView v0 = FighterViews[0];
			if (v0 != null && v0.Frame == _frame)          // drawn (an Empty view counts: the engine itself hides the fighter)
			{
				_noViewStreak = 0;
				return;
			}
			Player p = Main.LocalPlayer;
			if (p == null || !p.active || Main.gameMenu || !ShowsFighter(p))
				return;                                     // no 3D view was expected this frame
			_noViewStreak++;
			_noViewWhy = NoViewFrame[0] == _frame ? NoViewReason[0] : "no 3D view was drawn";
		}

		// ---------------------------------------------------------------- model files: warm cache, preload, eviction

		private static int _warming;
		private static long _warmedAt;

		/// <summary>
		/// Reads every model file once on a background thread (1 MB buffer, nothing kept) so the OS file cache is warm when a
		/// fighter is created: the load on the main thread then costs the parse and the texture upload, not the disk (a cold
		/// first load measured 203 ms, VERIFY_fighters_3d R.4). At most once every 10 minutes; never blocks the game.
		/// LAB ONLY: MELEE_LAB_NO_WARM=1 turns it off (to measure a cold load).
		/// </summary>
		public static void WarmModelFiles(string why)
		{
			if (Main.dedServ || string.Equals(Environment.GetEnvironmentVariable("MELEE_LAB_NO_WARM"), "1", StringComparison.Ordinal))
				return;
			long now = Stopwatch.GetTimestamp();
			if (_warmedAt != 0 && (now - _warmedAt) / (double)Stopwatch.Frequency < 600)
				return;
			if (Interlocked.Exchange(ref _warming, 1) == 1)
				return;
			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(cfg?.ModelsDir);
			var codes = new List<string>();
			foreach (MeleeRoster.Entry e in MeleeRoster.All) codes.Add(e.Code);
			codes.Add("Nn");
			var logger = ModContent.GetInstance<MeleeTerraria>()?.Logger;
			Task.Run(() =>
			{
				long t0 = Stopwatch.GetTimestamp(), bytes = 0;
				int files = 0, failed = 0;
				string firstError = null;
				var buf = new byte[1 << 20];
				try
				{
					foreach (string c in codes)
					{
						string d = Path.Combine(dir, c);
						IEnumerable<string> list;
						try
						{
							if (!Directory.Exists(d)) continue;
							list = Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories);
						}
						catch (Exception e) { failed++; firstError ??= d + ": " + e.Message; continue; }
						using IEnumerator<string> it = list.GetEnumerator();
						while (true)
						{
							string f;
							try { if (!it.MoveNext()) break; f = it.Current; }
							catch (Exception e) { failed++; firstError ??= d + ": " + e.Message; break; }   // a folder that went away
							if (!f.EndsWith(".mtbm", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
							// One unreadable file (locked, deleted, no permission) is skipped; the others are still warmed.
							try
							{
								using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
								int n;
								while ((n = fs.Read(buf, 0, buf.Length)) > 0) bytes += n;
								files++;
							}
							catch (Exception e) { failed++; firstError ??= f + ": " + e.Message; }
						}
					}
					logger?.Info(string.Format(CultureInfo.InvariantCulture, "[3d] model files warmed in the background ({0}): {1} files, {2:F1} MB in {3:F0} ms; nothing kept in memory{4}",
						why, files, bytes / 1048576.0, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency,
						failed == 0 ? "" : $"; {failed} file(s) or folder(s) could not be read, skipped (first: {firstError})"));
				}
				catch (Exception e) { logger?.Warn("[3d] warming the model files failed: " + e.Message); }
				finally
				{
					_warmedAt = Stopwatch.GetTimestamp();
					Interlocked.Exchange(ref _warming, 0);
				}
			});
		}

		/// <summary>
		/// EngineDriver.FighterCreating: load the model (body, articles, and the partner / other form when there is one) of
		/// the fighter about to be created, on that tick, so its first visible frame does not pay for it (the lab measured
		/// 132-169 ms the first time a non-Mario model was drawn). Main thread (PreUpdate).
		/// </summary>
		private static void Preload(int css)
		{
			if (Main.dedServ || Main.instance?.GraphicsDevice == null)
				return;
			string code = MeleeRoster.CodeOfCss(css);
			if (code == null)
				return;
			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(cfg?.ModelsDir);
			GraphicsDevice gd = Main.instance.GraphicsDevice;
			long t0 = Stopwatch.GetTimestamp();
			var codes = new List<string> { code };
			if (code == "Pp") codes.Add("Nn");           // Nana (drawn once the engine gives her pose)
			if (code == "Zd") codes.Add("Sk");           // Zelda <-> Sheik transform
			if (code == "Sk") codes.Add("Zd");
			// docs/TERRASMASH_MODES.md "CPU de entrenamiento": the CPU dummies of this creation (slots 1..3) load now too, in their
			// own costumes, and stay resident with slot 0's fighter.
			var loads = new List<(string Code, int Slot)>();
			foreach (string c in codes) loads.Add((c, 0));
			foreach (var (slot, kind) in CpuDummies.CreatingKinds())
			{
				string dc = MeleeRoster.CodeOfCss(kind);
				if (dc == null) continue;
				foreach (string c in dc == "Pp" ? new[] { dc, "Nn" } : dc == "Zd" ? new[] { dc, "Sk" } : dc == "Sk" ? new[] { dc, "Zd" } : new[] { dc })
				{
					loads.Add((c, slot));
					if (!codes.Contains(c)) codes.Add(c);
				}
			}
			_missingModel = null;
			double parse = 0, tex = 0;
			int loaded = 0;
			foreach (var (c, slot) in loads)
			{
				int costume = CostumeOf(slot, c);
				bool had = Bodies.ContainsKey(BodyKey(c, costume));
				MtbmModel body = Body(gd, dir, c, costume);
				if (body == null && c == code && slot == 0)
					_missingModel = MissingModelReason(c);
				MtbmModel[] arts = ArticlesOf(gd, dir, c);
				if (had) continue;
				foreach (MtbmModel m in Enumerate(body, arts)) { parse += m.ParseMs; tex += m.TextureMs; loaded++; }
			}
			_noViewStreak = 0;
			// Memory under control: only the fighter being created (with its partner / other form) and Mario (the lab rival,
			// the default) stay loaded. Main thread, between two draws: nothing is drawing with the evicted models.
			var keep = new HashSet<string>(codes) { "Mr" };
			int evicted = 0;
			foreach (string c in new List<string>(Bodies.Keys))
				if (!keep.Contains(CodeOfKey(c))) { Bodies[c]?.Dispose(); Bodies.Remove(c); evicted++; }
			foreach (string c in new List<string>(Articles.Keys))
				if (!keep.Contains(c)) { foreach (MtbmModel m in Articles[c]) m?.Dispose(); Articles.Remove(c); }
			DisposeLinkModels(keep);
			// kirby-preload: any Kirby in this creation (slot 0 or a CPU / P2-P4). NPC swallow and copy options do not gate it.
			if (!keep.Contains("Kb"))
			{
				ItemsArticles.EvictKirbyCopies();
				KirbyPreloadHooks.Creation(KirbyPreload.Active, null, false, false, false, false, null, ClearKirbyCopyShapes);
			}
			else
			{
				KirbyPreloadHost.Arm(gd, dir);
				KirbyPreloadHooks.Creation(KirbyPreload.Active, EffectsRenderer.AssetsIdentity, true, false, false, false, KirbyPreloadHost.Instance, ClearKirbyCopyShapes);
				KirbyPreloadHost.Take(ref parse, ref tex, ref loaded);
			}
			long cpu = 0, gpu = 0;
			int resident = 0;
			foreach (MtbmModel m in Enumerate(null, null, all: true)) { cpu += m.CpuBytes; gpu += m.GpuBytes; resident++; }
			Log(string.Format(CultureInfo.InvariantCulture,
				"preloaded {0} for character kind {1} in {2:F1} ms ({3} files loaded: read + parse {4:F1} ms, textures {5:F1} ms); " +
				"evicted {6} fighter(s); resident {7} models, ~{8:F1} MB managed + ~{9:F1} MB textures",
				string.Join(", ", codes), css, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency, loaded, parse, tex,
				evicted, resident, cpu / 1048576.0, gpu / 1048576.0));
		}

		/// <summary>
		/// kirby-preload: one model KirbyPreload names, into the cache the first draw uses (CopyModel's link models,
		/// ItemsArticles). A file that is not converted is skipped and not remembered missing. Counters feed the [3d] preload line.
		/// </summary>
		internal static void WarmOneCopy(KirbyPreload.ManagedModel file)
		{
			if (file.Name == null || _copyGd == null || string.IsNullOrEmpty(_kbWarmDir)) return;
			string path = Path.Combine(_kbWarmDir, "Kb", file.Name + ".mtbm");
			if (!File.Exists(path)) return;
			if (file.Article)
			{
				MtbmModel m = ItemsArticles.WarmExisting(_copyGd, path, "Kirby copy " + file.Name);
				if (m == null) return;
				_kbParse += m.ParseMs; _kbTex += m.TextureMs; _kbLoaded++;
				return;
			}
			string key = "Kb/" + file.Name;
			bool had = LinkModels.ContainsKey(key);
			MtbmModel copy = CopyModel(key, path);
			if (!had && copy != null) { _kbParse += copy.ParseMs; _kbTex += copy.TextureMs; _kbLoaded++; }
		}

		/// <summary>kirby-preload: resolver shapes for every copy, from the models just loaded when they loaded. One [3d] line.</summary>
		internal static void WarmCopyShapes()
		{
			if (string.IsNullOrEmpty(_kbWarmDir)) return;
			long t0 = Stopwatch.GetTimestamp();
			int n = KirbyCopies.Warm(_kbWarmDir, key => LinkModels.TryGetValue(key, out MtbmModel m) ? m : null);
			if (n > 0)
				Log(string.Format(CultureInfo.InvariantCulture, "preloaded Kirby copy shapes: {0} in {1:F1} ms",
					n, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency));
		}

		internal static void ArmKirbyWarm(GraphicsDevice gd, string dir)
		{
			_copyGd = gd;
			_kbWarmDir = dir;
			_kbParse = _kbTex = 0;
			_kbLoaded = 0;
		}

		internal static void TakeKirbyWarm(ref double parse, ref double tex, ref int loaded)
		{
			parse += _kbParse; tex += _kbTex; loaded += _kbLoaded;
			_kbParse = _kbTex = 0; _kbLoaded = 0;
		}

		private static IEnumerable<MtbmModel> Enumerate(MtbmModel body, MtbmModel[] arts, bool all = false)
		{
			if (all)
			{
				foreach (MtbmModel m in Bodies.Values) if (m != null) yield return m;
				foreach (MtbmModel[] a in Articles.Values) if (a != null) foreach (MtbmModel m in a) if (m != null) yield return m;
				foreach (MtbmModel m in LinkModels.Values) if (m != null) yield return m;
				foreach (MtbmModel m in ItemsArticles.KirbyModels()) if (m != null) yield return m;
				yield break;
			}
			if (body != null) yield return body;
			if (arts != null) foreach (MtbmModel m in arts) if (m != null) yield return m;
		}

		/// <summary>
		/// FighterDrawLayer found no 3D view for this slot: the fighter is NOT drawn (the 2D sprite fallback is retired).
		/// The reason is logged once per slot and reason, in English; the frames are counted in the 600-frame stats.
		/// </summary>
		public static void ReportNoView(int slot, Player player)
		{
			if (Main.gameMenu || Main.dedServ)
				return;
			string why = slot >= 0 && slot < NoViewFrame.Length && NoViewFrame[slot] == _frame ? NoViewReason[slot] : null;
			if (why == null)
			{
				if (!EngineConfig.Enabled)
					why = "the native engine is off (EngineConfig.UseMeleeEngine = false): the C# engine has no 3D pose";
				else if (player != null && !EngineDriver.Active(player))
					why = "the native engine is not active for this player (session starting, re-creating the fighter, or it gave up: see [engine] in client.log)";
				else
					why = "no 3D view was drawn for this slot this frame";
			}
			_noViewFrames++;
			WarnOnce($"noview{slot}:{why}", $"slot {slot}: no 3D view ({why}); the fighter is not drawn (no sprite fallback)");
		}

		private static void NoView(int slot, string why)
		{
			if (slot < 0 || slot >= NoViewFrame.Length) return;
			NoViewFrame[slot] = _frame;
			NoViewReason[slot] = why;
		}

		private static void NoViewAll(string why)
		{
			for (int i = 0; i < NoViewFrame.Length; i++) NoView(i, why);
		}

		public static void LogStats(string why)
		{
			if (_statN == 0)
			{
				Log($"{why}: no 3D frames measured" + (_poseFailures > 0 ? $"; fighter pose read failures {_poseFailures}" : "") +
				    (_noViewFrames > 0 ? $"; frames where a fighter had no 3D view (not drawn) {_noViewFrames}" : ""));
				return;
			}
			Log(string.Format(CultureInfo.InvariantCulture,
				"{0}: {1} frames; 3D render mean {2:F3} ms (skinning {3:F3} ms) max {4:F3} ms; frame interval mean {5:F2} ms max {6:F2} ms; " +
				"views max {7}, fighters max {8}; device state restored {9}/{10}; fighter pose read failures {11}; " +
				"frames where a fighter had no 3D view (not drawn) {12}",
				why, _statN, _sumRender / _statN, _sumSkin / _statN, _maxRender, _sumDt / Math.Max(1, _statN), _maxDt, _maxViews, _maxFighters,
				_stateOk, _stateOk + _stateBad, _poseFailures, _noViewFrames));
			_statN = 0; _sumRender = _maxRender = _sumDt = _maxDt = _sumSkin = 0; _maxViews = _maxFighters = 0;
		}

		// ---------------------------------------------------------------- the hook

		private static bool ShouldRender(out EngineSession s, out EngineConfig cfg)
		{
			s = null;
			cfg = null;
			if (Main.gameMenu || Main.dedServ)
				return false;
			if (_failed) { NoViewAll("the 3D renderer failed earlier (exception in client.log); it stays off until the mod reloads"); return false; }
			if (!EngineConfig.Enabled) { NoViewAll("the native engine is off (EngineConfig.UseMeleeEngine = false): the C# engine has no 3D pose"); return false; }
			if (LabNo3D) { NoViewAll("lab reference run, MELEE_LAB_NO3D=1"); return false; }
			cfg = ModContent.GetInstance<EngineConfig>();
			if (cfg == null) { NoViewAll("no EngineConfig"); return false; }   // RenderMode is retired: always 3D
			Player p = Main.LocalPlayer;
			if (p == null || !p.active || (!p.GetModPlayer<MeleePlayer>().MeleeModeActive && !EngineDriver.CompanionsOnly))
				return false;
			if (!EngineDriver.Active(p) && !EngineDriver.CompanionsOnly)
			{
				NoViewAll("the native engine is not active for this player (session starting, re-creating the fighter, or it gave up: see [engine] in client.log)");
				return false;
			}
			s = EngineDriver.Session;
			if (s == null) { NoViewAll("no engine session"); return false; }
			if (!MeleeCore.HasPose)
			{
				if (!_loggedNoPose)
				{
					_loggedNoPose = true;
					Log("the DLL does not export mtb_read_pose / mtb_read_item_pose: no fighter can be drawn in 3D");
				}
				NoViewAll("this melee_core.dll does not export mtb_read_pose");
				return false;
			}
			return true;
		}

		private static void OnPreDraw(GameTime gameTime)
		{
			_inDraw = true;
			_frame++;
			// The camera of this draw first (docs/RENDER_BUGS.md): the render targets use its zoom and its pixel grid.
			MeleeCameraSystem.PrepareFrame();
			HideBuffDrawFlags();
			HasLiveViews = false;
			_itemViewsUsed = 0;
			long now = Stopwatch.GetTimestamp();
			double dt = _lastTs == 0 ? 0 : (now - _lastTs) * 1000.0 / Stopwatch.Frequency;
			_lastTs = now;
			if (!ShouldRender(out EngineSession s, out EngineConfig cfg))
			{
				if (_capLabel != null) SaveScreenOnly();
				UpdateNoViewStreak();
				return;
			}

			GraphicsDevice gd = Main.instance.GraphicsDevice;
			RenderTargetBinding[] prevRt = gd.GetRenderTargets();
			BlendState pb = gd.BlendState;
			DepthStencilState pd = gd.DepthStencilState;
			RasterizerState pr = gd.RasterizerState;
			SamplerState ps = gd.SamplerStates[0], ps1 = gd.SamplerStates[1];
			Viewport pv = gd.Viewport;
			Rectangle psc = gd.ScissorRectangle;
			_skinTicks = 0;
			int fighters = 0;
			try
			{
				// g23: a setup failure (resources, camera) backs off every slot together. It does not set _failed unless the device is dead.
				if (_setupUntil > _frame)
				{
					for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
						if (HoldSlot(slot)) fighters++;
				}
				else
				{
					try
					{
						EnsureResources(gd);
						_lightMode = LightMode(cfg);
						_lightFloor = Math.Clamp(cfg.MinBrightness, 0f, 1f);
						// The zoom this draw will use (Melee's camera's, eased between sources), not last draw's Main.GameViewMatrix.
						MeleeCameraSystem.DrawCamera(out _, out _, out double camZoom);
						float zoom = (float)camZoom;
						if (!(zoom > 0.1f) || !float.IsFinite(zoom)) zoom = 1f;
						float density = MeleeUnits.ToPixels * zoom;
						int pix = Math.Clamp(cfg.PixelScale, 0, 8);
						string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(cfg.ModelsDir);

						_arenaRef = Arena();
						if (!s.LocalDetached) fighters += DrawSlot(gd, s, 0, s.State, density, zoom, pix, dir);
						// Slots 1..3: the lab rival, the CPU dummies (docs/TERRASMASH_MODES.md "CPU de entrenamiento").
						for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
							if (s.HasOther(slot) && !_failed) fighters += DrawSlot(gd, s, slot, s.OtherStates[slot], density, zoom, pix, dir);
					}
					catch (Exception e)
					{
						if (DeviceDead(e)) KillDevice(e);
						else
						{
							SetupBackoff(e);
							for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
							{
								RenderView hv = FighterViews[slot];
								if (hv != null && hv.Frame == _frame) fighters++;
							}
						}
					}
				}
			}
			finally
			{
				gd.SetRenderTargets(prevRt);
				gd.BlendState = pb; gd.DepthStencilState = pd; gd.RasterizerState = pr; gd.SamplerStates[0] = ps; gd.SamplerStates[1] = ps1;
				gd.Viewport = pv; gd.ScissorRectangle = psc;
			}
			bool restored = gd.BlendState == pb && gd.DepthStencilState == pd && gd.RasterizerState == pr && gd.SamplerStates[0] == ps && gd.SamplerStates[1] == ps1
				&& SameTargets(gd.GetRenderTargets(), prevRt) && gd.Viewport.Bounds == pv.Bounds;
			if (restored) _stateOk++; else _stateBad++;

			double renderMs = (Stopwatch.GetTimestamp() - now) * 1000.0 / Stopwatch.Frequency;
			_statN++;
			_sumRender += renderMs; _maxRender = Math.Max(_maxRender, renderMs);
			_sumSkin += _skinTicks * 1000.0 / Stopwatch.Frequency;
			if (dt > 0) { _sumDt += dt; _maxDt = Math.Max(_maxDt, dt); }
			int views = _itemViewsUsed;
			foreach (var v in FighterViews) if (v != null && v.Frame == _frame) views++;
			_maxViews = Math.Max(_maxViews, views);
			_maxFighters = Math.Max(_maxFighters, fighters);
			HasLiveViews = !_failed && views > 0;
			if (!_loggedFirst && HasLiveViews)
			{
				_loggedFirst = true;
				var v0 = FighterViews[0];
				Log($"first 3D frame: {fighters} fighter(s), {views} view(s), RT {v0?.Rt?.Width}x{v0?.Rt?.Height}, {v0?.Meshes} meshes, " +
				    $"{renderMs:F2} ms (loading included), state restored {restored}, lighting {_lightMode} (floor {_lightFloor:F2})");
			}
			UpdateNoViewStreak();
			if (_statN >= 600) LogStats("every 600 frames");
			if (_capLabel != null)
				SaveCaptures(restored, renderMs, fighters);
		}

		/// <summary>g23: draw one slot. A model exception skips this slot (last image, or the usual fallback once that image is
		/// gone), logs once per slot and model, and retries after a back-off. The other slots keep drawing. A dead device
		/// is the global kill. Returns 1 when this frame has a view for the slot. The back-off itself is SlotFault.</summary>
		private static int DrawSlot(GraphicsDevice gd, EngineSession s, int slot, in MtbFighterState st, float density, float zoom, int pix, string dir)
		{
			if ((uint)slot >= (uint)_fault.Length) return 0;
			if (SlotFault.InBackoff(_fault, slot, _frame))
			{
				HoldSlot(slot); // back-off: keep the last image, do not draw
				RenderView held = FighterViews[slot];
				return held != null && held.Frame == _frame ? 1 : 0;
			}
			int fk = st.FighterKind;
			_drawingModel = fk >= 0 && fk < CodeByFighterKind.Length ? CodeByFighterKind[fk] : "slot " + slot;
			try
			{
				bool ok = RenderFighter(gd, s, slot, st, density, zoom, pix, dir);
				SlotFault.Clear(_fault, slot);
				return ok ? 1 : 0;
			}
			catch (Exception e)
			{
				if (DeviceDead(e)) { KillDevice(e); return 0; }
				SlotFault.Arm(_fault, slot, _frame, ref _drawingModel, ref _failed, e, out string key, out string message);
				WarnOnce(key, message);
				HoldSlot(slot); // the image already in this slot; SlotFault did not kill the others
				RenderView held = FighterViews[slot];
				return held != null && held.Frame == _frame ? 1 : 0;
			}
		}

		/// <summary>The slot keeps the image already in its target for this frame. False when there is nothing good to keep
		/// (no target, or the last draw cleared it and then threw).</summary>
		private static bool HoldSlot(int slot)
		{
			if ((uint)slot >= (uint)FighterViews.Length) return false;
			RenderView v = FighterViews[slot];
			if (v == null || v.Rt == null || v.Rt.IsDisposed || v.DrawnFrame < 0 || v.Empty) return false;
			v.Frame = _frame;
			return true;
		}

		/// <summary>Resources or the camera threw. Every slot keeps its last image. The next try waits, then twice as long, capped.</summary>
		private static void SetupBackoff(Exception e)
		{
			int wait = _setupWait <= 0 ? SlotFault.FaultFirst : Math.Min(_setupWait * 2, SlotFault.FaultMax);
			_setupWait = wait;
			_setupUntil = _frame + wait;
			WarnOnce("drawsetup", $"drawing setup failed ({e.GetType().Name}: {e.Message}); every fighter keeps its last view or the fallback, retried after {wait} frames");
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++) HoldSlot(slot);
		}

		/// <summary>The device cannot draw again until the mod reloads. Anything else is a slot fault, including an ordinary
		/// InvalidOperationException. Walks InnerException. True for DeviceLostException, DeviceNotResetException, an
		/// ObjectDisposedException while the GraphicsDevice is disposed, a type name containing DeviceLost / DeviceRemoved /
		/// DeviceNotReset, or a message naming DXGI_ERROR_DEVICE_REMOVED, DXGI_ERROR_DEVICE_RESET, DXGI_ERROR_DEVICE_HUNG,
		/// "device removed", "device was removed" or "device lost".</summary>
		private static bool DeviceDead(Exception e) => SlotFault.DeviceDead(e, Main.instance?.GraphicsDevice?.IsDisposed ?? false);

		/// <summary>Global kill. The Terraria player is shown (UnavailableReason) until the mod reloads. Said once.</summary>
		private static void KillDevice(Exception e)
		{
			if (_failed) return;
			_failed = true;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Error("[3d] renderer failure: the device is lost (DeviceLostException, DeviceNotResetException, a disposed GraphicsDevice, or DXGI_ERROR_DEVICE_REMOVED / DEVICE_RESET / DEVICE_HUNG); the 3D renderer is off until the mod reloads; the Terraria player is shown: " + e);
		}

		private static void NoteModel(MtbmModel model)
		{
			if (!string.IsNullOrEmpty(model?.Path)) _drawingModel = model.Path;
		}

		private static bool SameTargets(RenderTargetBinding[] a, RenderTargetBinding[] b)
		{
			int na = a?.Length ?? 0, nb = b?.Length ?? 0;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i].RenderTarget != b[i].RenderTarget) return false;
			return true;
		}

		private static void EnsureResources(GraphicsDevice gd)
		{
			if (_fx == null || _fx.IsDisposed)
			{
				_fx = new BasicEffect(gd) { LightingEnabled = true, PreferPerPixelLighting = false, FogEnabled = false };
				// Melee-like fixed lights (RENDERER_3D.md A4): ambient 0.45 + one directional 0.75, from the upper left,
				// towards the stage. The camera looks down -Z like Melee's, so the light enters the screen.
				_fx.AmbientLightColor = new Vector3(0.45f);
				_fx.DirectionalLight0.Enabled = true;
				_fx.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(0.5f, -0.6f, -0.6f));
				_fx.DirectionalLight0.DiffuseColor = new Vector3(0.75f);
				_fx.DirectionalLight0.SpecularColor = Vector3.Zero;
				_fx.DirectionalLight1.Enabled = false;
				_fx.DirectionalLight2.Enabled = false;
				_fx.SpecularColor = Vector3.Zero;
				_fx.EmissiveColor = Vector3.Zero;
				_fx.World = Matrix.Identity;
			}
			_sb ??= new SpriteBatch(gd);
			// agent:renderer-2: the samplers and blend states (premultiplied RT: "over", the layer passes' lerp / multiply / add)
			// live in ModelPainter's context, with ModelTev's shader (HSD's TEV chain for the meshes the passes cannot do).
			if (_paint == null || _paint.Fx != _fx)
			{
				_paint?.Dispose();
				Effect tev = null;
				try { tev = ModelTevShader.Create(gd); }
				catch (Exception e) { WarnOnce("tevfx", "the TEV shader could not be created (" + e.Message + "): Peach's Toad spores and the SRCCLR afterimages use the old passes"); }
				_paint = ModelPaintContext.Create(gd, _fx, tev);
				_blendOver = _paint.Over;
			}
		}

		// ---------------------------------------------------------------- models

		/// <summary>The body cache key: the fighter's code plus the costume's file suffix ("Mr/Nr", "Mr/Ye").</summary>
		private static string BodyKey(string code, int costume) => code + "/" + CssCostume.FileSuffixByCode(code, costume);

		private static string CodeOfKey(string key) => key.Length > 2 && key[2] == '/' ? key[..2] : key;

		/// <summary>
		/// The costume a slot plays (agent:melee-ui): the port's costume in the published IMeleeMatchSetup when its fighter
		/// is this one, else the last select-screen plan's; 0 otherwise. Zelda and Sheik share the index (one door).
		/// Nana wears Popo's index (her own files: Nr, Ye, Aq, Wh).
		/// </summary>
		private static int CostumeOf(int slot, string code)
		{
			if (slot < 0 || slot > 3 || code == null)
				return 0;
			string want = code == "Nn" ? "Pp" : code;
			slot = Common.UI.Hud.HudSystem.PortOf(slot);
			try
			{
				PortBinding[] ports = MeleeMatchSetup.Current?.Ports;
				if (ports != null && slot < ports.Length && ports[slot].CharKind >= 0 && SameFighter(MeleeRoster.CodeOfCss(ports[slot].CharKind), want))
					return Math.Max(0, ports[slot].Costume);
				TerrasmashMatchPlan plan = CssMatchStart.LastMatchPlan;
				if (plan != null && slot < plan.CharKinds.Length && plan.CharKinds[slot] >= 0 && SameFighter(MeleeRoster.CodeOfCss(plan.CharKinds[slot]), want))
					return Math.Max(0, plan.Costumes[slot]);
			}
			catch (Exception)
			{
				// Nothing published yet: the default costume.
			}
			return 0;
		}

		private static bool SameFighter(string a, string b)
			=> a != null && (a == b || (a is "Zd" or "Sk") && (b is "Zd" or "Sk"));

		private static MtbmModel Body(GraphicsDevice gd, string dir, string code, int costume = 0)
		{
			string suffix = CssCostume.FileSuffixByCode(code, costume);
			string key = BodyKey(code, costume);
			if (Bodies.TryGetValue(key, out MtbmModel m))
				return m;
			string path = Path.Combine(dir, code, $"Pl{code}{suffix}.mtbm");
			if (suffix != "Nr" && !File.Exists(path))
			{
				// The costume's file is not converted (tools/model_convert --costumes-only): the default costume stands in.
				WarnOnce("costume" + code + suffix, $"no costume model {path}: {code} is drawn in its default colours");
				m = Body(gd, dir, code, 0);
				Bodies[key] = m;
				return m;
			}
			try
			{
				m = File.Exists(path) && !LabHiddenModel(code) ? MtbmModel.Load(path, gd) : null;
				if (m == null)
					Log($"no model {path}: this fighter cannot be drawn (no sprite fallback)");
				else
				{
					int unlit = 0, xlu = 0, layered = 0, refl = 0, vtx = 0;
					foreach (var me in m.Meshes)
					{
						if (!me.Lit) unlit++;
						if (me.Xlu) xlu++;
						if (me.Layers.Length > 0) layered++;
						if (me.BaseCoord == 1 || Array.Exists(me.Layers, l => l.Coord == 1)) refl++;
						if (me.UseVertexColor) vtx++;
					}
					Log($"model {path}: {m.JointCount} joints, {m.Meshes.Length} meshes, radius {m.BindRadius:F1} u; " +
					    $"materials: unlit {unlit}, translucent {xlu}, extra-texture {layered}, reflection {refl}, vertex colour {vtx}");
				}
			}
			catch (Exception e)
			{
				m = null;
				WarnOnce("body" + code + suffix, $"could not read {path}: {e.Message} (this fighter is not drawn)");
			}
			Bodies[key] = m;
			return m;
		}

		private static MtbmModel[] ArticlesOf(GraphicsDevice gd, string dir, string code)
		{
			if (Articles.TryGetValue(code, out MtbmModel[] a))
				return a;
			a = new MtbmModel[16];
			for (int i = 0; i < a.Length; i++)
			{
				string path = Path.Combine(dir, code, $"Pl{code}_art{i}.mtbm");
				if (!File.Exists(path)) continue;
				try { a[i] = MtbmModel.Load(path, gd); }
				catch (Exception e) { WarnOnce($"art{code}{i}", $"could not read {path}: {e.Message}"); }
			}
			Articles[code] = a;
			return a;
		}

		/// <summary>pose v1.1 header extension (MtbPoseHeaderExt: 16 B at offset 64 when header_size >= 80).</summary>
		private const int PoseHeaderV11 = 80;
		private const uint PoseFlagPure = 0x1, PoseFlagArticle = 0x2;
		private const int ArticleFromFighterFile = 0;

		/// <summary>The snapshot in _pose comes from a pure read (pose v1.1, MTB_PX_PURE).</summary>
		private static bool PoseIsPure() => H(8) >= PoseHeaderV11 && (BitConverter.ToUInt32(_pose, 64) & PoseFlagPure) != 0;

		/// <summary>The article model of the item snapshot in _pose, by the index the engine publishes: art_index of the
		/// Pl??.dat of art_owner_kind, which the converter writes as Pl??_art{art_index}.mtbm. Null when the engine does not
		/// know it (not a fighter's article) or that file is not converted.</summary>
		private static MtbmModel Article(GraphicsDevice gd, string dir, int kind, uint uid = 0)
		{
			if (KirbyCopyArticles.ModelName(kind) != null)
				return ItemsArticles.ResolveKirbyCopy(gd, dir, kind);
			if (H(8) < PoseHeaderV11 || (BitConverter.ToUInt32(_pose, 64) & PoseFlagArticle) == 0) return null;
			int source = H(68), index = H(72), owner = H(76);
			// agent:peach-items (docs/ITEMS_TERRARIA.md "Ronda 3"): ItCo common items and the turnip's faces (ItemsArticles.cs)
			MtbmModel pulled = ItemsArticles.Resolve(gd, dir, kind, uid, source, index, owner >= 0 && owner < CodeByFighterKind.Length ? CodeByFighterKind[owner] : null);
			if (pulled != null) return pulled;
			if (source != ArticleFromFighterFile || owner < 0 || owner >= CodeByFighterKind.Length) return null;
			string code = CodeByFighterKind[owner];
			MtbmModel[] arts = ArticlesOf(gd, dir, code);
			MtbmModel art = index >= 0 && index < arts.Length ? arts[index] : null;
			long key = ((long)owner << 40) | ((long)(uint)index << 20) | (uint)kind;
			if (!ArticleForKind.ContainsKey(key))
			{
				ArticleForKind[key] = index;
				Log(art != null
					? $"item kind {kind}: Pl{code}_art{index}.mtbm (article index published by the engine)"
					: $"item kind {kind}: the engine says Pl{code}_art{index}, which is not converted; not drawn");
			}
			return art != null && art.Meshes.Length > 0 ? art : null;
		}

		/// <summary>Second net after an item read: if the engine's arena moved, that kind is never read again.</summary>
		private static bool ArenaUnchanged(int kind)
		{
			uint arenaNow = Arena();
			if (arenaNow == _arenaRef) return true;
			PoseUnsafeItemKinds.Add(kind);
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn($"[3d] reading the pose of item kind {kind} moved the engine's arena ({_arenaRef} -> {arenaNow}): that kind is never read again");
			_arenaRef = arenaNow;
			return false;
		}

		/// <summary>The engine's arena counter (a pure read, the same the step does).</summary>
		private static uint Arena() => MeleeCore.ReadStateSlot(0, out MtbFighterState st) >= 0 ? st.ArenaUsed : 0u;

		// ---------------------------------------------------------------- pose

		/// <summary>Bytes of the snapshot now in _pose, or the DLL's negative return code (MeleeCore.E_*), or
		/// PoseUnknownHeader. A pure read refuses with E_MUTATED (-15) / E_UNSUPPORTED (-16) and writes nothing.</summary>
		private static int ReadPose(bool item, int slot, uint uid)
		{
			int n = item ? MeleeCore.ReadItemPose(uid, MeleeCore.PoseWorld, _pose, _pose.Length)
			             : MeleeCore.ReadPose(slot, MeleeCore.PoseWorld, _pose, _pose.Length);
			if (n > _pose.Length)
			{
				_pose = new byte[n + 4096];
				n = item ? MeleeCore.ReadItemPose(uid, MeleeCore.PoseWorld, _pose, _pose.Length)
				         : MeleeCore.ReadPose(slot, MeleeCore.PoseWorld, _pose, _pose.Length);
			}
			if (n < 0) return n;
			if (n < MeleeCore.PoseHeaderSize) return PoseUnknownHeader;
			if (BitConverter.ToUInt32(_pose, 0) != MeleeCore.PoseMagic || BitConverter.ToUInt32(_pose, 4) != MeleeCore.PoseVersion
			    || BitConverter.ToUInt32(_pose, 12) != MeleeCore.PoseJointSize || BitConverter.ToUInt32(_pose, 16) != MeleeCore.PoseDObjSize)
			{
				WarnOnce("posehdr", "unknown pose header (magic/version/sizes)");
				return PoseUnknownHeader;
			}
			return n;
		}

		private static int H(int off) => BitConverter.ToInt32(_pose, off);

		/// <summary>From the snapshot in _pose: S[mi] = W * IBM[mi] for every model joint, and the visible meshes. ds = its
		/// MTB v2.21 draw state (ReadDrawState) or null: RBILLBOARD then turns by the joint's own rotate.z (displayfunc.c
		/// mkRBillBoardMtx) instead of the angle deduced from the matrices.</summary>
		private static bool BuildSkin(MtbmModel model, bool item, bool[] vis, byte[] ds = null)
		{
			int hs = H(8), nj = H(36), nd = H(40);
			int nmj = model.JointCount;
			if (_s.Length < nmj * 12) _s = new float[nmj * 12];
			Array.Clear(_s, 0, nmj * 12);
			Array.Clear(vis, 0, Math.Min(vis.Length, model.Meshes.Length));
			int mapped = 0;
			for (int e = 0; e < nj; e++)
			{
				int o = hs + e * MeleeCore.PoseJointSize;
				int mi = H(o + 52);
				uint fl = BitConverter.ToUInt32(_pose, o + 60);
				if (!item && (fl & MeleeCore.PjInserted) != 0) continue;
				if (item && mi < 0) mi = e;
				if (mi < 0 || mi >= nmj) continue;
				float[] I = model.Ibm[mi];
				int so = mi * 12;
				for (int k = 0; k < 12; k++) _bbW[k] = BitConverter.ToSingle(_pose, o + k * 4);
				// HSD billboards (JOBJ_*BILLBOARD): applied at display time, which the DLL never runs (HsdMaterial.Billboard).
				if (model.AnyBillboard && (model.JointFlags[mi] & HsdMaterial.JobjBillboardField) != 0)
				{
					int pe = H(o + 56);
					float[] par = null;
					if (pe >= 0 && pe < nj)
					{
						int po = hs + pe * MeleeCore.PoseJointSize;
						for (int k = 0; k < 12; k++) _bbP[k] = BitConverter.ToSingle(_pose, po + k * 4);
						par = _bbP;
					}
					float rz = ds != null ? DrawState.RotZ(ds, e) : float.NaN;
					if (HsdMaterial.Billboard(_bbW, 0, par, 0, model.JointFlags[mi], rz, _bbD)) Array.Copy(_bbD, _bbW, 12);
				}
				for (int r = 0; r < 3; r++)
				{
					float w0 = _bbW[r * 4], w1 = _bbW[r * 4 + 1], w2 = _bbW[r * 4 + 2], w3 = _bbW[r * 4 + 3];
					for (int c = 0; c < 4; c++)
						_s[so + r * 4 + c] = w0 * I[c] + w1 * I[4 + c] + w2 * I[8 + c] + (c == 3 ? w3 : 0f);
				}
				mapped++;
			}
			int dob = hs + nj * MeleeCore.PoseJointSize;
			for (int d = 0; d < nd; d++)
			{
				int o = dob + d * MeleeCore.PoseDObjSize;
				int mi = H(o + 4);
				uint fl = BitConverter.ToUInt32(_pose, o + 12);
				if (item && mi < 0) mi = d;
				if (mi < 0 || mi >= model.Meshes.Length || mi >= vis.Length) continue;
				// INSERTED skipped. METAL DObjs are not in the body file (model_index -1): MetalLook restores the normal meshes.
				if ((fl & (MeleeCore.PdMetal | MeleeCore.PdInserted)) != 0 || (fl & MeleeCore.PdVisible) == 0) continue;
				if (model.Meshes[mi].SkinMode == 2) { WarnOnce("skin2", "mesh with skin_mode 2 (dynamic right): not drawn"); continue; }
				vis[mi] = true;
			}
			if (mapped < nmj) WarnOnce("map" + model.Path, $"{model.Path}: {mapped}/{nmj} joints have a pose");
			return mapped > 0;
		}

		/// <summary>CPU skinning of the visible meshes: v = sum w * S[j] * v_bind (MTBM rule), up to 8 influences.</summary>
		private static void Skin(MtbmModel model, bool[] vis, ref Vector4 box) => Skin(model, vis, _s, ref box);

		/// <summary>Skin with the given skin matrices (u09c: the parts copy's own, while _s keeps the body's).</summary>
		private static void Skin(MtbmModel model, bool[] vis, float[] S, ref Vector4 box)
		{
			long t0 = Stopwatch.GetTimestamp();
			int nmj = model.JointCount;
			for (int mi = 0; mi < model.Meshes.Length; mi++)
			{
				if (!vis[mi]) continue;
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
					if (rx < box.X) box.X = rx;
					if (ry < box.Y) box.Y = ry;
					if (rx > box.Z) box.Z = rx;
					if (ry > box.W) box.W = ry;
				}
			}
			_skinTicks += Stopwatch.GetTimestamp() - t0;
		}

		private static Vector4 EmptyBox => new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

		// ---------------------------------------------------------------- one fighter (+ its items)

		private static bool RenderFighter(GraphicsDevice gd, EngineSession s, int slot, in MtbFighterState st, float density, float zoom, int pix, string dir)
		{
			int fk = st.FighterKind;
			string code = fk >= 0 && fk < CodeByFighterKind.Length ? CodeByFighterKind[fk] : null;
			if (code == null) { NoView(slot, $"fighter kind {fk} has no model code"); return false; }
			int costume = CostumeOf(slot, code);   // u09b: once per frame (its port lookup allocates); Kirby's copy uses it too
			MtbmModel body = Body(gd, dir, code, costume);
			if (body == null)
			{
				string missing = $"no readable model {Path.Combine(dir, code, $"Pl{code}Nr.mtbm")}";
				NoView(slot, missing);
				if (slot == 0) _missingModel = MissingModelReason(code);
				return false;
			}
			if (slot == 0) _missingModel = null;
			NoteModel(body);
			int rc = ReadPose(false, slot, 0);
			if (rc < 0)
			{

				NoView(slot, $"mtb_read_pose returned {DescribePoseRc(rc)}");
				// Said once per slot and code, never every frame: this frame (and every failing one) draws nothing for the slot.
				_poseFailures++;
				WarnOnce($"fighterpose{slot}_{rc}", $"slot {slot} ({code}, fighter kind {fk}): mtb_read_pose returned {DescribePoseRc(rc)}; " +
				                                   "the fighter is not drawn on such frames (the count is in the 600-frame stats)");
				return false;
			}
			if (Arena() != _arenaRef)
			{
				// Not a device error. The pose read wrote the engine, so every slot's snapshot is untrustworthy: 3D stays off.
				// Never seen (2 x 2892 lab frames identical): if a fighter read ever touches the engine, 3D goes off.
				_failed = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Error($"[3d] reading the pose of slot {slot} changed the engine's arena ({_arenaRef} -> {Arena()}): 3D off, the fighters are not drawn");
				NoViewAll("a pose read moved the engine's arena: the 3D renderer is off");
				return false;
			}

			RenderView view = FighterViews[slot] ??= new RenderView { Slot = slot };
			view.Tag = code;
			view.HasBodyBounds = false;
			// Keep rendering a current RT (transparent when only the body was present), so held views cannot undo the blink.
			bool hideNpcBody = (Common.Combat.HitBridge.Owns(Main.LocalPlayer) || Common.Combat.HitBridge.OwnsCompanions(Main.LocalPlayer))
			    && Common.Combat.HitBridge.Victims.Brains[slot].HideNpcProtectedModel(st.Frame);
			uint drawFlags = BitConverter.ToUInt32(_pose, 52);
			if ((drawFlags & MeleeCore.PhDrawn) == 0)
			{
				view.Frame = _frame;
				view.Empty = true;
				// ftDrawCommon's accessory visibility is independent of body PhDrawn (x21FC_flag.b7).
				NearModels.Clear(); NearEmissive.Clear(); NearMetal.Clear(); FarItems.Clear();
				Vector4 extraBox = EmptyBox;
				int extras = PoseIsPure() ? AddAccessoryAndLinks(gd, s, slot, dir, drawFlags, ref extraBox, 0) : 0;
				if (extras > 0 && extraBox.X <= extraBox.Z)
				{
					view.Empty = false; view.NearItems = extras; view.SessionSpawn = s.Spawns;
					FighterLighting.State extraLight = LightStates[slot];
					FighterLighting.Update(extraLight, EngineDriver.UnitsToWorld((extraBox.X + extraBox.Z) * 0.5f, (extraBox.Y + extraBox.W) * 0.5f),
					    (extraBox.Z - extraBox.X) * 0.5f * MeleeUnits.ToPixels, (extraBox.W - extraBox.Y) * 0.5f * MeleeUnits.ToPixels, Stopwatch.GetTimestamp());
					LightRig extraRig = FighterLighting.Rig(extraLight, _lightMode, _lightFloor);
					DrawView(gd, view, extraBox, density, zoom, pix, extraRig, () =>
					{
						for (int k = 0; k < extras; k++) DrawModel(gd, NearModels[k], NearVis[k], view, false);
						for (int k = 0; k < extras; k++) DrawModel(gd, NearModels[k], NearVis[k], view, true);
					});
				}
				// Ice Climbers: Melee draws Nana by her own flags (Popo swallowed, hidden...): she may still be drawn alone.
				if (code == "Pp") { Partner alone = ReadPartner(gd, slot, dir); if (alone.Ok) DrawPartnerView(gd, slot, alone, density, zoom, pix); }
				return true;
			}
			if (_vis.Length < body.Meshes.Length) _vis = new bool[body.Meshes.Length + 64];
			if (!BuildSkin(body, false, _vis)) { NoView(slot, $"no joint of the pose maps to {code}'s model"); return false; }
			// u09b: a parts copy (Donkey Kong, Jigglypuff, Mewtwo, Falco, G&W) appends DObjs that shift the DLL's model_index:
			// the body's meshes by joint and chain position instead (KirbyCopyModels); the copy's own meshes are added below.
			bool kirbyParts = code == "Kb" && KirbyCopyModels.HasAppended(_pose, body) && KirbyCopyModels.BodyVisibility(_pose, body, _vis) > 0;
			// u09c: while a parts copy lasts Melee hides every base mesh of Kirby and the copy's own model IS his body, so its bounds
			// are the body's (before, the base meshes alone were asked for a box and the five copies ended in "no visible mesh": the
			// Terraria player for as long as the copy lasted). A copy model that cannot be drawn leaves Kirby as he was (KirbyPlain).
			MtbmModel kbBody = null;
			KirbyCopyModels.BodyDraw kbDraw = KirbyCopyModels.BodyDraw.None;
			if (code == "Kb")
			{
				_copyGd = gd;   // CopyModel (the resolver's loader) uploads the copy's textures with it
				while (NearVis.Count == 0) NearVis.Add(new bool[64]);
				bool[] kbVis = NearVis[0];
				kbDraw = KirbyCopyModels.ChooseBody(KirbyCopies, KirbyPlain, dir, slot, CssCostume.FileSuffixByCode("Kb", costume), _pose, body, _vis, kirbyParts, ref _kbS, ref kbVis, out kbBody);
				NearVis[0] = kbVis;
				if (kirbyParts && kbBody == null && !_kbPartsSaid)
				{
					_kbPartsSaid = true;
					WarnOnce("kbparts", $"Kirby (slot {slot}): a copy appended DObjs ({H(36)} live joints) that no converted Kb\\PlKb??Cp??.mtbm matches " +
					                    "(tools/model_convert: MeleeModelConvert --kirby-copies <files_dir> <models_dir>); " +
					                    (kbDraw == KirbyCopyModels.BodyDraw.Plain ? "Kirby is drawn without the copy's body parts" : "Kirby cannot be drawn while the copy lasts"));
				}
			}
			// g23: metal. A parts copy that drew its own model (the _metal file, or the parts meshes flagged MetalLook) is the
			// body. Every other fighter, and Kirby without that model, keeps the last non-metal meshes. Cold start unhides group 0.
			// Neither path calls NoView while a mesh came back, so metal never becomes the Terraria player.
			bool tint = (kbDraw & KirbyCopyModels.BodyDraw.MetalLook) != 0;
			if (kbBody == null)
			{
				if (MetalLook.Apply(_metalMem, slot, body, drawFlags, _vis)) tint = true;
				else if ((drawFlags & MetalLook.Flag) != 0 && MetalLook.UnhideBody(_pose, body, _vis) > 0) tint = true;
			}
			else NoteModel(kbBody);
			Vector4 box = EmptyBox;
			Skin(body, _vis, ref box);
			if (kbBody != null) { DrawState.Clear(kbBody); Skin(kbBody, NearVis[0], _kbS, ref box); }
			if (box.X > box.Z) { NoView(slot, "no visible mesh"); return false; }
			// The body only: nearby items must not postpone this fighter's off-screen damage.
			view.BodyBounds = new NativeHostView.Box { Left = box.X, Right = box.Z, Bottom = box.Y, Top = box.W, PosX = st.PosX, PosY = st.PosY };
			view.HasBodyBounds = true;
			var bodyVis = (bool[])_vis.Clone();

			// Items of this fighter, Mario's fireball (kind 48 -> PlMr_art0) included: the 2D fireball sprite is retired.
			NearModels.Clear();
			NearEmissive.Clear();
			NearMetal.Clear();
			FarItems.Clear();
			int nearUsed = 0;
			float cx0 = (box.X + box.Z) * 0.5f, cy0 = (box.Y + box.W) * 0.5f;
			// World light (RENDERER_3D.md, lighting section): sampled around the BODY every drawn frame, whatever the
			// mode, so a mode switch never shows a stale light. Terraria's light map only; the engine is not read again.
			FighterLighting.State ls = LightStates[slot];
			FighterLighting.Update(ls, EngineDriver.UnitsToWorld(cx0, cy0), (box.Z - box.X) * 0.5f * MeleeUnits.ToPixels,
			                       (box.W - box.Y) * 0.5f * MeleeUnits.ToPixels, Stopwatch.GetTimestamp());
			LightRig rig = FighterLighting.Rig(ls, _lightMode, _lightFloor);
			bool purePoses = PoseIsPure(); // _pose still holds this fighter's snapshot
			// u09b: Kirby's copy (its parts and its hat), from this snapshot before the items read theirs into _pose; it is
			// part of the body, so it blinks with it (hideNpcBody).
			if (code == "Kb" && !hideNpcBody) nearUsed = AddKirbyCopy(gd, dir, slot, kbBody, drawFlags, ref box, nearUsed, (kbDraw & KirbyCopyModels.BodyDraw.MetalLook) != 0);
			for (int i = 0; i < s.ItemCount; i++)
			{
				MtbItemState it = s.Items[i];
				if (it.OwnerSlot != slot && !ItemsArticles.AdoptsOrphan(slot, it.OwnerSlot, s.HasOther)) continue;   // agent:peach-items: items of nobody in slot 0's pass
				if (!purePoses)
				{
					WarnOnce("impurepose", "this melee_core.dll has no pure pose reads (pose v1.1): item poses are not read, items get no 3D model");
					break;
				}
				if (PoseUnsafeItemKinds.Contains(it.Kind)) continue;
				int irc = ReadPose(true, 0, it.Uid);
				if (irc < 0)
				{
					WarnOnce($"itempose{it.Kind}_{irc}", $"item kind {it.Kind} of {code}: mtb_read_item_pose returned {DescribePoseRc(irc)}; not drawn in 3D");
					continue;
				}
				if (!ArenaUnchanged(it.Kind)) continue;
				MtbmModel art = Article(gd, dir, it.Kind, it.Uid);
				if (art == null)
				{
					if (KirbyCopyArticles.EffectOnly(it.Kind)) continue;
					WarnOnce("noart" + it.Kind, $"item kind {it.Kind} of {code}: no article model (source {H(68)}, index {H(72)}, owner kind {H(76)}); not drawn in 3D");
					continue;
				}
				float ax = BitConverter.ToSingle(_pose, H(8) + 12), ay = BitConverter.ToSingle(_pose, H(8) + 28);
				bool near = MathF.Abs(ax - cx0) < NearItemUnits && MathF.Abs(ay - cy0) < NearItemUnits && !NearModels.Contains(art);
				if (!near)
				{
					FarItems.Add((it.Uid, it.Kind, it.Msid, art));
					continue;
				}
				while (NearVis.Count <= nearUsed) NearVis.Add(new bool[64]);
				bool[] iv = NearVis[nearUsed];
				if (iv.Length < art.Meshes.Length) NearVis[nearUsed] = iv = new bool[art.Meshes.Length];
				byte[] ids = ReadDrawState(NativeDrawState.SourceItem, it.Uid, -1);
				NoteModel(art);
				if (!BuildSkin(art, true, iv, ids)) continue;
				ApplyDraw(gd, art, ids, it.Kind);
				Skin(art, iv, ref box);
				AddNear(art, ProjectileLightCatalog.Classify(it.Kind, it.Msid).DrawEmissiveMesh);
				nearUsed++;
			}
			// The accessory (Samus's throw beam) and the chain links (MTB v2.19): in this view, like near items.
			if (purePoses) nearUsed = AddAccessoryAndLinks(gd, s, slot, dir, drawFlags, ref box, nearUsed);

			// Ice Climbers: Nana, the slot's partner fighter (mtb_read_pose_sub): in this view when near Popo, else her own (below).
			Partner partner = default;
			bool partnerNear = false;
			if (code == "Pp")
			{
				partner = ReadPartner(gd, slot, dir);
				partnerNear = partner.Ok && MathF.Abs(partner.Cx - cx0) < NearPartnerUnits && MathF.Abs(partner.Cy - cy0) < NearPartnerUnits;
				if (partnerNear) AddPartnerToView(partner, ref box, ref nearUsed);
			}

			view.Empty = false;
			view.NearItems = nearUsed;
			view.SessionSpawn = s.Spawns;
			if (_capLabel != null) view.LightInfo = rig.Describe() + "; " + ls.Samples();
			// Classified near meshes are drawn once, after the body, inside this same DrawView.
			// EmissiveDrawPlan is the order the offline test uses. Lights off keeps every mesh on this rig.
			_nearFrame.Bind(gd, view, hideNpcBody ? null : body, bodyVis, nearUsed,
				code == "Gw" ? CostumeOf(slot, code) : -1, rig, ProjectileLightsOn(), slot, partnerNear ? partner.Model : null, tint);
			DrawView(gd, view, box, density, zoom, pix, rig, () => EmissiveDrawPlan.Draw(_nearFrame));
			if (partner.Ok && !partnerNear) DrawPartnerView(gd, slot, partner, density, zoom, pix);   // Nana away from Popo

			foreach (var (uid, kind, msid, art) in FarItems)
			{
				if (_itemViewsUsed >= MaxItemViews) break;
				if (PoseUnsafeItemKinds.Contains(kind) || ReadPose(true, 0, uid) < 0 || !ArenaUnchanged(kind)) continue;
				bool[] iv = NearVis.Count > nearUsed ? NearVis[nearUsed] : null;
				if (iv == null || iv.Length < art.Meshes.Length) { iv = new bool[Math.Max(64, art.Meshes.Length)]; if (NearVis.Count > nearUsed) NearVis[nearUsed] = iv; else NearVis.Add(iv); }
				byte[] fds = ReadDrawState(NativeDrawState.SourceItem, uid, -1);
				NoteModel(art);
				if (!BuildSkin(art, true, iv, fds)) continue;
				ApplyDraw(gd, art, fds, kind);
				Vector4 ib = EmptyBox;
				Skin(art, iv, ref ib);
				if (ib.X > ib.Z) continue;
				if (ItemViews.Count <= _itemViewsUsed) ItemViews.Add(new RenderView());
				RenderView v = ItemViews[_itemViewsUsed++];
				v.Slot = -1; v.ItemUid = uid; v.ItemKind = kind; v.Tag = code + "_k" + kind; v.Empty = false; v.NearItems = 0;
				// A classified far item is drawn once, on the Melee rig, so cave light does not dim it.
				// Unclassified far items keep a sample of the world light, unsmoothed (no history).
				bool emissiveFar = ProjectileLightsOn() && ProjectileLightCatalog.Classify(kind, msid).DrawEmissiveMesh;
				LightRig irig;
				if (emissiveFar)
					irig = FighterLighting.MeleeFixedRig();
				else
				{
					FighterLighting.Update(ItemLight, EngineDriver.UnitsToWorld((ib.X + ib.Z) * 0.5f, (ib.Y + ib.W) * 0.5f),
					                       (ib.Z - ib.X) * 0.5f * MeleeUnits.ToPixels, (ib.W - ib.Y) * 0.5f * MeleeUnits.ToPixels, Stopwatch.GetTimestamp(), smooth: false);
					irig = FighterLighting.Rig(ItemLight, _lightMode, _lightFloor);
				}
				if (_capLabel != null) v.LightInfo = irig.Describe();
				DrawView(gd, v, ib, density, zoom, pix, irig, () =>
				{
					DrawModel(gd, art, iv, v, false);
					DrawModel(gd, art, iv, v, true);
				});
			}
			return true;
		}

		// ---------------------------------------------------------------- Kirby's copy abilities (u09b)

		// u09b round 2: names, keys, paths and shapes built once (KirbyCopyModels.Resolver); nothing allocated per frame once warm.
		private static readonly KirbyCopyModels.Resolver KirbyCopies = new(CopyModel);
		private static readonly KirbyCopyModels.PlainBody KirbyPlain = new();   // u09c: Kirby's last copy-less meshes (the fallback of a missing copy model)
		private static float[] _kbS = new float[64 * 12];                       // u09c: the parts model's skin matrices (_s stays the body's)
		private static GraphicsDevice _copyGd;
		private static string _kbWarmDir;
		private static double _kbParse, _kbTex;
		private static int _kbLoaded;
		private static bool _kirbyCopyUnsafe, _kbPartsSaid, _kbHatPartSaid;
		private static readonly bool[] _kbHatSaid = new bool[33];

		/// <summary>u09b (KirbyCopyModels): Kirby's copy, added to this view's near models from the fighter snapshot now in _pose.
		/// kbBody: the parts copy's model (PlKb&lt;costume&gt;Cp?? whose trees match the snapshot, tested on the files' shapes; only
		/// the match is loaded), which RenderFighter resolved and skinned with the body (u09c: it IS Kirby's body, its visibility
		/// is NearVis[0]; nearUsed is 0 here); null without a parts copy. The hat: which one and whether Melee draws it come from
		/// mtb_read_kirby_copy (NativeKirbyCopy); without that export no hat is drawn (said once). Metal tints the hat's group 0
		/// with the body (the hat's group 2 is not a separate file). metalLook tints kbBody only when it is the normal parts
		/// meshes standing in for a missing _metal file (Mr. Game &amp; Watch); the _metal file itself is not tinted.
		/// A hat that cannot be drawn never hides Kirby: his body is already in the view.</summary>
		private static int AddKirbyCopy(GraphicsDevice gd, string dir, int slot, MtbmModel kbBody, uint drawFlags, ref Vector4 box, int nearUsed, bool metalLook)
		{
			_copyGd = gd;
			if (kbBody != null)
			{
				AddNear(kbBody, false, metalLook);
				nearUsed++;
			}
			if (_kirbyCopyUnsafe) return nearUsed;
			if (!NativeKirbyCopy.Available)
			{
				WarnOnce("nokbcopy", "this melee_core.dll has no mtb_read_kirby_copy (u09b): Kirby's copy hats are not drawn (the five parts copies are)");
				return nearUsed;
			}
			bool ok = NativeKirbyCopy.TryRead(slot, out MtbKirbyCopy kc);
			if (Arena() != _arenaRef)
			{
				_kirbyCopyUnsafe = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn($"[3d] mtb_read_kirby_copy moved the engine's arena ({_arenaRef} -> {Arena()}): Kirby's hats are never read again");
				_arenaRef = Arena();
				return nearUsed;
			}
			if (!ok || !KirbyCopyModels.HatDrawn(drawFlags, kc)) return nearUsed;
			MtbmModel hat = KirbyCopies.Hat(dir, kc.CopyKind, out bool converted);
			if (hat == null)
			{
				int k = kc.CopyKind >= 0 && kc.CopyKind < _kbHatSaid.Length ? kc.CopyKind : 0;
				if (!_kbHatSaid[k])
				{
					_kbHatSaid[k] = true;
					WarnOnce("kbhat" + kc.CopyKind, converted
						? $"Kirby's copy hat of fighter kind {kc.CopyKind} could not be read; not drawn"
						: $"Kirby's copy hat of fighter kind {kc.CopyKind}: no converted Kb\\PlKbCp??_hat.mtbm (tools/model_convert: MeleeModelConvert --kirby-copies <files_dir> <models_dir>); not drawn");
				}
				return nearUsed;
			}
			if (hat.Meshes.Length == 0) return nearUsed;
			while (NearVis.Count <= nearUsed) NearVis.Add(new bool[64]);
			if (NearVis[nearUsed].Length < hat.Meshes.Length) NearVis[nearUsed] = new bool[hat.Meshes.Length];
			if (_s.Length < hat.JointCount * 12) _s = new float[hat.JointCount * 12];
			if (!KirbyCopyModels.HatSkin(_pose, hat, kc.AttachPart, _s, NearVis[nearUsed]))
			{
				if (!_kbHatPartSaid)
				{
					_kbHatPartSaid = true;
					WarnOnce("kbhatpart", $"Kirby's copy hat: {hat.Path} is not a hat file (source {hat.Source}) or the pose has no part {kc.AttachPart}; not drawn");
				}
				return nearUsed;
			}
			DrawState.Clear(hat);
			Skin(hat, NearVis[nearUsed], ref box);
			AddNear(hat, false, (drawFlags & KirbyCopyModels.PoseMetal) != 0);
			return nearUsed + 1;
		}

		/// <summary>The resolver's loader: &lt;dir&gt;/Kb/&lt;name&gt;.mtbm under key "Kb/&lt;name&gt;", cached with the link models (dropped
		/// with Kirby's); null (said once) when unreadable. Only a cache miss allocates.</summary>
		private static MtbmModel CopyModel(string key, string path)
		{
			if (!LinkModels.TryGetValue(key, out MtbmModel m))
			{
				try { m = MtbmModel.Load(path, _copyGd); }
				catch (Exception e) { m = null; WarnOnce("xload" + key, $"could not read {path}: {e.Message}"); }
				LinkModels[key] = m;
				if (m != null) Log($"Kirby's copy: {key}.mtbm ({m.JointCount} joints, {m.Meshes.Length} meshes, source {m.Source})");
			}
			return m;
		}

		// ---------------------------------------------------------------- accessory and chain links (MTB v2.19)

		/// <summary>agent:grapple-links (NativeAccessory; docs/ARTICLES_MODELS.md "Rayo de agarre completo"): the fighter's
		/// accessory (Samus's grapple beam during her throws, PlSs_art4: 34 live joints of which 25 are JOBJ_INSTANCE, see
		/// InstanceMap) and the links of its chain items (Samus's grapple 96, Link's / Young Link's hookshot 62/63, Sheik's
		/// chain 97, Ness's yo-yo 102, the Ice Climbers' belay string 113), skinned into this view's near models. Pure reads,
		/// with the same arena net as the items; a DLL without the exports draws neither (said once).</summary>
		private static int AddAccessoryAndLinks(GraphicsDevice gd, EngineSession s, int slot, string dir, uint drawFlags, ref Vector4 box, int nearUsed)
		{
			LinkPoolUsed.Clear();
			if ((drawFlags & NativeAccessory.PoseHeaderAccessory) != 0 && !_accessoryUnsafe)
			{
				if (!NativeAccessory.HasAccessory)
					WarnOnce("noacc", "this melee_core.dll has no mtb_read_accessory_pose (MTB v2.19): fighter accessories (Samus's throw beam) are not drawn");
				else
				{
					int rc = NativeAccessory.ReadAccessoryPose(slot, MeleeCore.PoseWorld, _pose, _pose.Length);
					if (rc > _pose.Length) { _pose = new byte[rc + 4096]; rc = NativeAccessory.ReadAccessoryPose(slot, MeleeCore.PoseWorld, _pose, _pose.Length); }
					rc = CheckExtraPose(rc);
					if (rc >= 0 && Arena() != _arenaRef)
					{
						_accessoryUnsafe = true;
						ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn($"[3d] reading an accessory pose moved the engine's arena ({_arenaRef} -> {Arena()}): accessories are never read again");
						_arenaRef = Arena();
					}
					else if (rc >= 0 && (BitConverter.ToUInt32(_pose, 52) & MeleeCore.PhDrawn) != 0)
					{
						// R03: Melee's respawn platform is the fighter's accessory during Rebirth / RebirthWait (ft_0D4D.c ftCo_800D4FF4:
						// ftCommon_SetAccessory(PlCo.dat ftLoadCommonData +0x20), which the engine exports without an article name.
						MtbmModel acc = H(68) < 0 && InRebirth(s, slot) ? RebirthPlatformModel(gd, dir) : ExtraModel(gd, dir, "accessory");
						if (acc != null && acc.Meshes.Length > 0)
						{
							while (NearVis.Count <= nearUsed) NearVis.Add(new bool[64]);
							if (NearVis[nearUsed].Length < acc.Meshes.Length) NearVis[nearUsed] = new bool[acc.Meshes.Length];
							bool[] av = NearVis[nearUsed];
							byte[] ads = ReadDrawState(NativeDrawState.SourceAccessory, (uint)slot, -1);
							NoteModel(acc);
							if (BuildSkinMapped(acc, av, ads)) { ApplyDrawMapped(gd, acc, ads); Skin(acc, av, ref box); AddNear(acc, false); nearUsed++; }
						}
					}
					else if (rc < 0 && rc != MeleeCore.E_NO_FIGHTER)
						WarnOnce($"accpose{rc}", $"slot {slot}: mtb_read_accessory_pose returned {DescribePoseRc(rc)}; the accessory is not drawn on such frames");
				}
			}
			for (int i = 0; i < s.ItemCount; i++)
			{
				MtbItemState it = s.Items[i];
				if (it.OwnerSlot != slot || Array.IndexOf(ChainItemKinds, it.Kind) < 0 || PoseUnsafeItemKinds.Contains(it.Kind)) continue;
				if (!NativeAccessory.HasLinks)
				{
					WarnOnce("nolinks", "this melee_core.dll has no mtb_read_link_pose (MTB v2.19): chain links (grapple, hookshot, yo-yo, belay) are not drawn");
					break;
				}
				int n = NativeAccessory.CountItemLinks(it.Uid);
				for (int k = 0; k < n && k < 512; k++)
				{
					int rc = NativeAccessory.ReadLinkPose(it.Uid, k, MeleeCore.PoseWorld, _pose, _pose.Length);
					if (rc > _pose.Length) { _pose = new byte[rc + 4096]; rc = NativeAccessory.ReadLinkPose(it.Uid, k, MeleeCore.PoseWorld, _pose, _pose.Length); }
					rc = CheckExtraPose(rc);
					if (rc < 0)
					{
						WarnOnce($"linkpose{it.Kind}_{rc}", $"item kind {it.Kind}: mtb_read_link_pose returned {DescribePoseRc(rc)}; that link is not drawn on such frames");
						continue;
					}
					if (!ArenaUnchanged(it.Kind)) break;
					if ((BitConverter.ToUInt32(_pose, 92) & NativeAccessory.LinkDrawn) == 0) continue;
					MtbmModel src = ExtraModel(gd, dir, "link of item kind " + it.Kind);
					if (src == null || src.Meshes.Length == 0) continue;
					MtbmModel inst = LinkInstance(src);
					while (NearVis.Count <= nearUsed) NearVis.Add(new bool[64]);
					if (NearVis[nearUsed].Length < inst.Meshes.Length) NearVis[nearUsed] = new bool[inst.Meshes.Length];
					bool[] lv = NearVis[nearUsed];
					byte[] lds = ReadDrawState(NativeDrawState.SourceLink, it.Uid, k);
					NoteModel(inst);
					if (!BuildSkin(inst, true, lv, lds)) continue;
					ApplyDraw(gd, inst, lds);
					Skin(inst, lv, ref box);
					AddNear(inst, false);
					nearUsed++;
				}
			}
			return nearUsed;
		}

		/// <summary>The v2.19 read's result n checked against the snapshot now in _pose: n, a negative E_*, or PoseUnknownHeader
		/// (not magic / version / sizes, or header_size below 96).</summary>
		private static int CheckExtraPose(int n)
		{
			if (n < 0) return n;
			if (n < NativeAccessory.HeaderV12 || BitConverter.ToUInt32(_pose, 0) != MeleeCore.PoseMagic || BitConverter.ToUInt32(_pose, 4) != MeleeCore.PoseVersion
			    || BitConverter.ToUInt32(_pose, 12) != MeleeCore.PoseJointSize || BitConverter.ToUInt32(_pose, 16) != MeleeCore.PoseDObjSize
			    || H(8) < NativeAccessory.HeaderV12)
			{
				WarnOnce("posehdr12", "unknown accessory / link pose header (magic/version/sizes)");
				return PoseUnknownHeader;
			}
			return n;
		}

		/// <summary>The model of the v2.19 snapshot in _pose, by its article ext: art_source 0 = Pl??_art{index}.mtbm (the
		/// article list the items use), 4 = Pl??_art{index}_spec{offset:X2}.mtbm (a joint of the article's special attributes,
		/// converted on its own). Null (said once) when the engine does not know it or the file is not converted.</summary>
		private static MtbmModel ExtraModel(GraphicsDevice gd, string dir, string what)
		{
			int source = H(68), index = H(72), owner = H(76), offset = H(80);
			string code = owner >= 0 && owner < CodeByFighterKind.Length ? CodeByFighterKind[owner] : null;
			if (code == null || index < 0)
			{
				WarnOnce($"xart{what}{source}", $"{what}: the engine names no article (source {source}, index {index}, owner kind {owner}); not drawn");
				return null;
			}
			if (source == ArticleFromFighterFile)
			{
				MtbmModel[] arts = ArticlesOf(gd, dir, code);
				MtbmModel a = index < arts.Length ? arts[index] : null;
				if (a == null) WarnOnce($"xart{code}{index}", $"{what}: Pl{code}_art{index}.mtbm is not converted; not drawn");
				return a;
			}
			if (source != NativeAccessory.ArtFighterSpec || offset < 0)
			{
				WarnOnce($"xsrc{what}{source}", $"{what}: unknown article source {source}; not drawn");
				return null;
			}
			string name = $"Pl{code}_art{index}_spec{offset:X2}";
			string key = code + "/" + name;
			if (!LinkModels.TryGetValue(key, out MtbmModel m))
			{
				string path = Path.Combine(dir, code, name + ".mtbm");
				try { m = File.Exists(path) ? MtbmModel.Load(path, gd) : null; }
				catch (Exception e) { m = null; WarnOnce("xload" + key, $"could not read {path}: {e.Message}"); }
				LinkModels[key] = m;
				Log(m != null ? $"{what}: {code}/{name}.mtbm (article {index}, special attributes +0x{offset:X2})" : $"{what}: {path} is not converted; not drawn");
			}
			return m;
		}

		/// <summary>R03: ftCo_MS_Rebirth / ftCo_MS_RebirthWait, the motions that carry the respawn platform (ft_0D4D.c).</summary>
		private const int ActionRebirth = 12, ActionRebirthWait = 13;

		private static bool InRebirth(EngineSession s, int slot)
		{
			MtbFighterState st = slot == 0 ? s.State : s.OtherStates[slot];
			return st.ActionState == ActionRebirth || st.ActionState == ActionRebirthWait;
		}

		/// <summary>
		/// R03: the respawn platform's model, converted from the user's PlCo.dat (ftLoadCommonData's RespawnPlatform.Model) by
		/// tools/model_convert --common into &lt;models&gt;/Co/PlCo_rebirth.mtbm. The engine poses, scales (respawn_platform_scale)
		/// and animates it as Melee does; this only names the file. Null (said once) when it is not converted.
		/// </summary>
		private static MtbmModel RebirthPlatformModel(GraphicsDevice gd, string dir)
		{
			const string key = "Co/PlCo_rebirth";
			if (!LinkModels.TryGetValue(key, out MtbmModel m))
			{
				string path = Path.Combine(dir, "Co", "PlCo_rebirth.mtbm");
				try { m = File.Exists(path) ? MtbmModel.Load(path, gd) : null; }
				catch (Exception e) { m = null; WarnOnce("xload" + key, $"could not read {path}: {e.Message}"); }
				LinkModels[key] = m;
				Log(m != null ? "respawn platform: Co/PlCo_rebirth.mtbm (PlCo.dat ftLoadCommonData RespawnPlatform)"
				              : $"respawn platform: {path} is not converted (tools/model_convert: MeleeModelConvert --common <files_dir> <models_dir>); not drawn");
			}
			return m;
		}

		/// <summary>A drawable copy of src for this view (several links share one model; each needs its own skinning).</summary>
		private static MtbmModel LinkInstance(MtbmModel src)
		{
			if (!LinkPool.TryGetValue(src, out List<MtbmModel> pool)) LinkPool[src] = pool = new List<MtbmModel>();
			LinkPoolUsed.TryGetValue(src, out int used);
			if (used >= pool.Count) pool.Add(src.Instance());
			LinkPoolUsed[src] = used + 1;
			return pool[used];
		}

		/// <summary>Skin matrices of the accessory snapshot in _pose through its InstanceMap (JOBJ_INSTANCE joints); ds = its
		/// draw state (RBILLBOARD's rotate.z of the JObj drawn at each file joint) or null.</summary>
		private static bool BuildSkinMapped(MtbmModel model, bool[] vis, byte[] ds = null)
		{
			if (!InstanceMaps.TryGetValue(model, out InstanceMap map))
				InstanceMaps[model] = map = InstanceMap.Build(model.Parent, model.JointFlags, Array.ConvertAll(model.Meshes, me => me.Joint));
			int nj = model.JointCount;
			if (_s.Length < nj * 12) _s = new float[nj * 12];
			if (_iw.Length < nj * 12) { _iw = new float[nj * 12]; _ip = new float[nj * 12]; }
			if (_ihw.Length < nj) { _ihw = new bool[nj]; _ihp = new bool[nj]; }
			bool ok = map.BuildSkin(_pose, model.Ibm, model.JointFlags, model.Meshes.Length, _s, vis, _iw, _ip, _ihw, _ihp, ds);
			if (!ok) WarnOnce("imap" + model.Path, $"{model.Path}: the live tree ({H(36)} joints) does not match the file ({map.FileOfEntry.Length} live joints); not drawn");
			return ok;
		}

		// ---------------------------------------------------------------- draw state (MTB v2.21, agent:renderer-2)

		/// <summary>The draw state (NativeDrawState, DrawState) of the snapshot now in _pose, read from the same source into
		/// _draw; null without the export, on a failed read, a tree that does not match the pose, or after a read moved the
		/// engine's arena (never seen; then never read again). Said once each.</summary>
		private static byte[] ReadDrawState(int source, uint id, int link)
		{
			if (_drawUnsafe) return null;
			if (!NativeDrawState.Available)
			{
				if (!_drawLogged)
				{
					_drawLogged = true;
					Log("this melee_core.dll has no mtb_read_draw_state (MTB v2.21): articles keep their files' materials (no MatAnim) and RBILLBOARD's rotate.z is deduced from the matrices");
				}
				return null;
			}
			int n = NativeDrawState.Read(source, id, link, _draw, _draw.Length);
			if (n > _draw.Length) { _draw = new byte[n + 4096]; n = NativeDrawState.Read(source, id, link, _draw, _draw.Length); }
			if (n >= 0 && Arena() != _arenaRef)
			{
				_drawUnsafe = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn($"[3d] reading a draw state moved the engine's arena ({_arenaRef} -> {Arena()}): draw states are never read again");
				_arenaRef = Arena();
				return null;
			}
			if (n < 0)
			{
				WarnOnce($"draw{source}_{n}", $"mtb_read_draw_state (source {source}) returned {DescribePoseRc(n)}; that object keeps its file's materials on such frames");
				return null;
			}
			if (!DrawState.Valid(_draw, n, H(36), H(40)))
			{
				WarnOnce($"drawtree{source}", $"mtb_read_draw_state (source {source}): unknown layout or a tree that is not the pose's; that object keeps its file's materials");
				return null;
			}
			if (!_drawLogged)
			{
				_drawLogged = true;
				Log("mtb_read_draw_state found (MTB v2.21): articles show the engine's MatAnim (texture frames, UV scroll, colour, alpha) and RBILLBOARD turns by the joint's own rotate.z");
			}
			return _draw;
		}

		/// <summary>This frame's materials onto the model's meshes (DrawState.Apply), or the files' when there is no draw state.</summary>
		private static void ApplyDraw(GraphicsDevice gd, MtbmModel model, byte[] ds, int itemKind = -1)
		{
			if (ds == null) DrawState.Clear(model);
			else DrawState.Apply(gd, model, _pose, ds, null, itemKind);
		}

		/// <summary>The accessory's: live DObj k -> file mesh through its InstanceMap; the instance copies show their source's.</summary>
		private static void ApplyDrawMapped(GraphicsDevice gd, MtbmModel model, byte[] ds)
		{
			if (ds == null || !InstanceMaps.TryGetValue(model, out InstanceMap map)) { DrawState.Clear(model); return; }
			int dob = H(8) + H(36) * MeleeCore.PoseJointSize;
			DrawState.Apply(gd, model, _pose, ds, d =>
			{
				int mi = H(dob + d * MeleeCore.PoseDObjSize + 4);
				return mi >= 0 && mi < map.RealMeshOrder.Length ? map.RealMeshOrder[mi] : -1;
			});
			if (map.MeshSource != null)
				for (int k = 0; k < model.Meshes.Length && k < map.MeshSource.Length; k++)
					if (map.MeshSource[k] != k) DrawState.CopyLive(model.Meshes[map.MeshSource[k]], model.Meshes[k]);
		}

		/// <summary>kirby-preload: the Kb/ copy models and copy articles, so a new ModelsDir cannot keep the previous folder's meshes.</summary>
		internal static void EvictKirbyCopyModels()
		{
			foreach (string key in new List<string>(LinkModels.Keys))
			{
				if (key == null || key.Length < 3 || !key.StartsWith("Kb/", StringComparison.Ordinal))
					continue;
				LinkModels[key]?.Dispose();
				LinkModels.Remove(key);
			}
			ItemsArticles.EvictKirbyCopies();
		}

		/// <summary>kirby-preload: resolver probes die with the models (Kirby left, or the models folder changed).</summary>
		internal static void ClearKirbyCopyShapes() => KirbyCopies.Clear();

		/// <summary>Drops the link models (and every drawable copy and instance map) of the codes not in keep (all when null).</summary>
		private static void DisposeLinkModels(HashSet<string> keep)
		{
			foreach (string key in new List<string>(LinkModels.Keys))
			{
				if (keep != null && keep.Contains(key.Substring(0, key.IndexOf('/')))) continue;
				LinkModels[key]?.Dispose();
				LinkModels.Remove(key);
			}
			LinkPool.Clear();
			LinkPoolUsed.Clear();
			InstanceMaps.Clear();
		}

		// ---------------------------------------------------------------- the partner fighter (Nana)

		/// <summary>Nana's skinned model for this frame (ReadPartner): drawn in Popo's view when near, else in her own.</summary>
		private struct Partner
		{
			public bool Ok;
			public MtbmModel Model;
			public bool[] Vis;
			public bool Metal;
			public Vector4 Box;
			public float Cx => (Box.X + Box.Z) * 0.5f;
			public float Cy => (Box.Y + Box.W) * 0.5f;
		}

		/// <summary>True when the loaded melee_core.dll exports mtb_read_pose_sub (MTB v2.8); said once in client.log.</summary>
		private static bool PartnerPoseAvailable()
		{
			bool has = NativeNana.HasPoseSub;
			if (!_poseSubLogged)
			{
				_poseSubLogged = true;
				if (NativeNana.BindError != null) WarnOnce("posesub", NativeNana.BindError);
				Log(has
					? "mtb_read_pose_sub found (MTB v2.8): the Ice Climbers' Nana is drawn with PlNnNr.mtbm"
					: "this melee_core.dll has no mtb_read_pose_sub (MTB v2.8, docs/FIGHTERS_3D.md): the Ice Climbers' Nana is not drawn");
			}
			return has;
		}

		/// <summary>
		/// Nana: sub-fighter 1 of the slot (mtb_read_pose_sub: pure, the mtb_read_pose layout, header source 2, id = slot,
		/// kind 11), skinned with PlNnNr.mtbm. Nothing (Ok false), silently, when she does not exist (MTB_E_NO_FIGHTER: dead,
		/// or not an Ice Climbers slot) or Melee does not draw her this frame (her own MTB_PH_DRAWN). Leaves _pose holding
		/// her snapshot.
		/// </summary>
		private static Partner ReadPartner(GraphicsDevice gd, int slot, string dir)
		{
			var p = default(Partner);
			if (!PartnerPoseAvailable())
				return p;
			int n = NativeNana.ReadPoseSub(slot, NativeNana.SubPartner, MeleeCore.PoseWorld, _pose, _pose.Length);
			if (n > _pose.Length)
			{
				_pose = new byte[n + 4096];
				n = NativeNana.ReadPoseSub(slot, NativeNana.SubPartner, MeleeCore.PoseWorld, _pose, _pose.Length);
			}
			if (n < 0)
			{
				if (n != MeleeCore.E_NO_FIGHTER) WarnOnce($"subpose{n}", $"slot {slot}: mtb_read_pose_sub returned {DescribePoseRc(n)}; Nana not drawn");
				return p;
			}
			if (Arena() != _arenaRef)
			{
				// Not a device error. The pose read wrote the engine, so every slot's snapshot is untrustworthy: 3D stays off.
				// Never seen (0 game writes measured, docs/FIGHTERS_3D.md): if a read ever touches the engine, 3D goes off.
				_failed = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Error($"[3d] reading Nana's pose (slot {slot}) changed the engine's arena: 3D off, the fighters are not drawn");
				NoViewAll("a pose read moved the engine's arena: the 3D renderer is off");
				return p;
			}
			if (n < MeleeCore.PoseHeaderSize || BitConverter.ToUInt32(_pose, 0) != MeleeCore.PoseMagic || BitConverter.ToUInt32(_pose, 4) != MeleeCore.PoseVersion
			    || BitConverter.ToUInt32(_pose, 12) != MeleeCore.PoseJointSize || BitConverter.ToUInt32(_pose, 16) != MeleeCore.PoseDObjSize
			    || H(8) < MeleeCore.PoseHeaderSize || H(8) > n)
			{
				WarnOnce("subposehdr", "mtb_read_pose_sub: unknown pose header (magic/version/sizes); Nana not drawn");
				return p;
			}
			if (H(20) != NativeNana.PoseSourceSub || H(24) != slot || H(28) != NativeNana.FighterKindNana)
			{
				WarnOnce($"subwho{H(20)}_{H(28)}", $"mtb_read_pose_sub gave source {H(20)}, slot {H(24)}, fighter kind {H(28)}: not Nana (2, {slot}, 11); not drawn");
				return p;
			}
			if ((BitConverter.ToUInt32(_pose, 52) & MeleeCore.PhDrawn) == 0)
				return p;   // Melee does not draw her this frame (invisible / hidden): neither do we
			MtbmModel nana = Body(gd, dir, CodeByFighterKind[NativeNana.FighterKindNana], CostumeOf(slot, "Nn"));
			if (nana == null)
			{
				WarnOnce("nanamodel", MissingModelReason(CodeByFighterKind[NativeNana.FighterKindNana]) + "; Popo is drawn alone");
				return p;
			}
			bool[] v = PartnerVis[slot];
			if (v == null || v.Length < nana.Meshes.Length) PartnerVis[slot] = v = new bool[Math.Max(64, nana.Meshes.Length)];
			NoteModel(nana);
			if (!BuildSkin(nana, false, v)) return p;
			// Her own memory: PlNn must not replace Popo's last non-metal meshes in this slot.
			uint nflags = BitConverter.ToUInt32(_pose, 52);
			bool nanaMetal = MetalLook.Apply(_nanaMetal, slot, nana, nflags, v);
			if (!nanaMetal && (nflags & MetalLook.Flag) != 0 && MetalLook.UnhideBody(_pose, nana, v) > 0) nanaMetal = true;
			Vector4 b = EmptyBox;
			Skin(nana, v, ref b);
			if (b.X > b.Z) return p;   // no visible mesh
			// nana-hits: she blinks by her own recovery window. Her box and her view stay, so nothing else of the frame moves.
			if ((Common.Combat.HitBridge.Owns(Main.LocalPlayer) || Common.Combat.HitBridge.OwnsCompanions(Main.LocalPlayer)) && EngineDriver.Session != null
			    && Common.Combat.HitBridge.Victims.Brains[Common.Combat.HitVictimSet.PartnerOf(slot)].HideNpcProtectedModel(EngineDriver.Session.State.Frame))
				Array.Clear(v);
			p.Ok = true; p.Model = nana; p.Vis = v; p.Box = b; p.Metal = nanaMetal;
			return p;
		}

		/// <summary>Nana near Popo: one more model of Popo's view (one depth buffer, as Melee draws the two).</summary>
		private static void AddPartnerToView(in Partner p, ref Vector4 box, ref int nearUsed)
		{
			while (NearVis.Count <= nearUsed) NearVis.Add(new bool[64]);
			bool[] v = NearVis[nearUsed];
			if (v.Length < p.Model.Meshes.Length) NearVis[nearUsed] = v = new bool[p.Model.Meshes.Length];
			Array.Clear(v);
			Array.Copy(p.Vis, v, p.Model.Meshes.Length);
			AddNear(p.Model, false, p.Metal);
			nearUsed++;
			box.X = MathF.Min(box.X, p.Box.X); box.Y = MathF.Min(box.Y, p.Box.Y);
			box.Z = MathF.Max(box.Z, p.Box.Z); box.W = MathF.Max(box.W, p.Box.W);
		}

		/// <summary>
		/// Nana away from Popo (or drawn while he is not): a view of her own, like a flying item (FighterDrawLayer paints every
		/// item view), lit by her own smoothed sample of Terraria's light. Her skinned vertices are still the ones ReadPartner
		/// left: nothing skins PlNnNr.mtbm in between.
		/// </summary>
		private static void DrawPartnerView(GraphicsDevice gd, int slot, Partner p, float density, float zoom, int pix)
		{
			if (_itemViewsUsed >= MaxItemViews) { WarnOnce("nanaviews", "no free view for Nana (16 item views in use); not drawn this frame"); return; }
			if (ItemViews.Count <= _itemViewsUsed) ItemViews.Add(new RenderView());
			RenderView v = ItemViews[_itemViewsUsed++];
			v.Slot = -1; v.ItemUid = 0; v.ItemKind = -NativeNana.FighterKindNana; v.Tag = "Nn_slot" + slot; v.Empty = false; v.NearItems = 0;
			Vector4 b = p.Box;
			FighterLighting.State ls = PartnerLightStates[slot];
			FighterLighting.Update(ls, EngineDriver.UnitsToWorld(p.Cx, p.Cy), (b.Z - b.X) * 0.5f * MeleeUnits.ToPixels,
			                       (b.W - b.Y) * 0.5f * MeleeUnits.ToPixels, Stopwatch.GetTimestamp());
			LightRig rig = FighterLighting.Rig(ls, _lightMode, _lightFloor);
			if (_capLabel != null) v.LightInfo = rig.Describe() + "; " + ls.Samples();
			MtbmModel m = p.Model;
			bool[] vis = p.Vis;
			DrawView(gd, v, b, density, zoom, pix, rig, () =>
			{
				DrawModel(gd, m, vis, v, false, -1, slot, 1, p.Metal);
				DrawModel(gd, m, vis, v, true, -1, slot, 1, p.Metal);
			});
		}

		// ---------------------------------------------------------------- drawing

		/// <summary>Keeps <see cref="NearEmissive"/> and <see cref="NearMetal"/> the same length as <see cref="NearModels"/>.</summary>
		private static void AddNear(MtbmModel model, bool emissive, bool metal = false)
		{
			NearModels.Add(model);
			NearEmissive.Add(emissive);
			NearMetal.Add(metal);
		}

		/// <summary>Config missing uses the default (on). Off skips the emissive pass and the far Melee rig.</summary>
		private static bool ProjectileLightsOn()
		{
			EngineConfig cfg = ModContent.GetInstance<EngineConfig>();
			return cfg == null || cfg.ProjectileLights;
		}

		/// <summary>
		/// Adapter so FighterRenderer and the offline test share <see cref="EmissiveDrawPlan"/>.
		/// Restores blend, depth, rasterizer, UnlitTint and the body rig even when a mesh draw throws.
		/// </summary>
		sealed class NearDrawFrame : IEmissiveFrame
		{
			public GraphicsDevice Gd;
			public RenderView View;
			public MtbmModel Body;
			public bool[] BodyVis;
			public int NearUsed;
			public int Costume;
            public int HealingSlot;
            public MtbmModel HealingPartner;
			public LightRig BodyRig;
			public bool BodyMetal;
			public bool LightsOn { get; private set; }
			Vector3 _savedTint;
			BlendState _blend;
			DepthStencilState _depth;
			RasterizerState _raster;

			public void Bind(GraphicsDevice gd, RenderView view, MtbmModel body, bool[] bodyVis, int nearUsed, int costume, LightRig rig, bool lightsOn, int healingSlot, MtbmModel healingPartner, bool metalBody)
			{
				Gd = gd; View = view; Body = body; BodyVis = bodyVis; NearUsed = nearUsed; Costume = costume;
				BodyRig = rig; LightsOn = lightsOn; HealingSlot=healingSlot; HealingPartner=healingPartner; BodyMetal = metalBody;
			}

			public int NearCount => NearUsed;
			public bool NearIsEmissive(int index) => (uint)index < (uint)NearEmissive.Count && NearEmissive[index];

			public void DrawBody(bool translucent)
			{
				if (Body == null) return;
				DrawModel(Gd, Body, BodyVis, View, translucent, Costume, HealingSlot, 0, BodyMetal);
			}

			public void DrawNear(int index, bool translucent)
				=> DrawModel(Gd, NearModels[index], NearVis[index], View, translucent, -1, ReferenceEquals(NearModels[index], HealingPartner) ? HealingSlot : -1, 1,
					(uint)index < (uint)NearMetal.Count && NearMetal[index]);

			public void SetUnlitTint(float r, float g, float b)
			{
				_unlitTint = new Vector3(r, g, b);
				_paint.UnlitTint = _unlitTint;
			}

			public void SaveDevice()
			{
				_savedTint = _unlitTint;
				_blend = Gd.BlendState;
				_depth = Gd.DepthStencilState;
				_raster = Gd.RasterizerState;
			}

			public void ApplyMeleeFixedRig() => FighterLighting.MeleeFixedRig().ApplyTo(_fx);

			public void RestoreDevice()
			{
				_unlitTint = _savedTint;
				_paint.UnlitTint = _savedTint;
				BodyRig.ApplyTo(_fx);
				Gd.BlendState = _blend;
				Gd.DepthStencilState = _depth;
				Gd.RasterizerState = _raster;
			}
		}

		private static void DrawView(GraphicsDevice gd, RenderView v, Vector4 box, float density, float zoom, int pix, in LightRig rig, Action draw)
		{
			float hw = (box.Z - box.X) * 0.5f + ViewMarginUnits, hh = (box.W - box.Y) * 0.5f + ViewMarginUnits;
			int needW = (int)MathF.Ceiling(hw * 2f * density) + 2, needH = (int)MathF.Ceiling(hh * 2f * density) + 2;
			needW = Math.Clamp(needW, 8, 2048); needH = Math.Clamp(needH, 8, 2048);
			RenderTarget2D rtBefore = v.Rt;
			EnsureRt(gd, v, needW, needH, pix);
			// A resized target disposed the previous image. Do not present the blank one if the draw then throws.
			if (!ReferenceEquals(rtBefore, v.Rt)) { v.Frame = -1; v.DrawnFrame = -1; }
			// The centre goes where the first texel lands exactly on a backbuffer pixel with THIS draw's camera (CameraRig.Align;
			// docs/RENDER_BUGS.md): one texel = one pixel, nothing resampled, and the model rendered around that centre stays where
			// the engine put it. The old snap to the texel grid in world units shimmered against the screen (RENDER_BUGS cause 2).
			Vector2 wc = EngineDriver.UnitsToWorld((box.X + box.Z) * 0.5f, (box.Y + box.W) * 0.5f);
			MeleeCameraSystem.DrawCamera(out double camX, out double camY, out double camZoom);
			var aligned = new Vector2((float)CameraRig.Align(wc.X, camX, camZoom, Main.screenWidth, v.Rt.Width),
			                          (float)CameraRig.Align(wc.Y, camY, camZoom, Main.screenHeight, v.Rt.Height));
			CollisionMesh origin = EngineDriver.Session?.Mesh;
			float cxU, cyU;
			Vector2 world;
			if (origin != null && float.IsFinite(aligned.X) && float.IsFinite(aligned.Y))
			{
				cxU = TileCollision.PxToUnitsX(aligned.X, origin.OriginPxX);
				cyU = TileCollision.PxToUnitsY(aligned.Y, origin.OriginPxY);
				world = aligned;
			}
			else
			{
				cxU = MathF.Round((box.X + box.Z) * 0.5f * density) / density;
				cyU = MathF.Round((box.Y + box.W) * 0.5f * density) / density;
				world = EngineDriver.UnitsToWorld(cxU, cyU);
			}
			float drawScale = 1f / zoom;
			float wU = v.Rt.Width / density, hU = v.Rt.Height / density;
			RenderTarget2D target = pix > 0 ? v.Low : v.Rt;
			// A throw before the clear keeps the previous image (HoldSlot). The clear destroys it.
			bool cleared = false;
			try
			{
				gd.SetRenderTarget(target);
				gd.Viewport = new Viewport(0, 0, target.Width, target.Height);
				gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
				cleared = true;
				v.CxU = cxU; v.CyU = cyU; v.World = world; v.DrawScale = drawScale;
				v.DrawnFrame = _frame; v.Frame = _frame; v.Meshes = 0; v.Tris = 0;
				gd.BlendState = _blendOver;
				gd.DepthStencilState = DepthStencilState.Default;
				gd.RasterizerState = RasterizerState.CullNone;
				// Melee's camera looks down -Z with +X right and +Y up; orthographic, Melee units.
				_fx.View = Matrix.CreateLookAt(new Vector3(v.CxU, v.CyU, 1000f), new Vector3(v.CxU, v.CyU, 0f), Vector3.Up);
				_fx.Projection = Matrix.CreateOrthographic(wU, hU, 1f, 2000f);
				rig.ApplyTo(_fx);
				// Unlit meshes (no RENDER_DIFFUSE) keep their flat colour, times the world light in the Terraria / Mixed modes
				// (the rig's ambient over Melee's ambient = the mean world light; exactly 1 in Melee mode and at noon outdoors).
				_unlitTint = Vector3.Clamp(rig.Ambient / FighterLighting.MeleeAmbient, Vector3.Zero, Vector3.One);
				_paint.UnlitTint = _unlitTint;
				draw();
				if (pix > 0)
				{
					// Pixel look: low-res render, then ONE nearest-neighbour upscale into the full-size RT.
					gd.SetRenderTarget(v.Rt);
					gd.Clear(Color.Transparent);
					_sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
					_sb.Draw(v.Low, new Rectangle(0, 0, v.Rt.Width, v.Rt.Height), new Rectangle(0, 0, v.Low.Width, v.Low.Height), Color.White);
					_sb.End();
				}
			}
			catch
			{
				if (cleared) { v.Frame = -1; v.DrawnFrame = -1; }
				throw;
			}
		}

		private static void EnsureRt(GraphicsDevice gd, RenderView v, int w, int h, int pix)
		{
			bool ok = v.Rt != null && !v.Rt.IsDisposed && v.Rt.Width >= w && v.Rt.Height >= h
			          && v.Rt.Width <= w * 2 + 64 && v.Rt.Height <= h * 2 + 64
			          && ((pix > 0) == (v.Low != null)) && (pix == 0 || (v.Low != null && !v.Low.IsDisposed && v.Low.Width == (v.Rt.Width + pix - 1) / pix && v.Low.Height == (v.Rt.Height + pix - 1) / pix));
			if (ok) return;
			DisposeView(v);
			int rw = (w + w / 4 + 31) & ~31, rh = (h + h / 4 + 31) & ~31;
			if (pix > 0)
			{
				rw = (rw + pix - 1) / pix * pix; rh = (rh + pix - 1) / pix * pix;
				v.Rt = new RenderTarget2D(gd, rw, rh, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
				v.Low = new RenderTarget2D(gd, rw / pix, rh / pix, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
			}
			else
				v.Rt = new RenderTarget2D(gd, rw, rh, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
		}

		/// <summary>One pass of the visible meshes of a model: the opaque ones (xlu false) or the translucent ones. The mesh
		/// drawing itself is ModelPainter (agent:renderer-2: Terraria-free, so an offline FNA harness runs the same code): the
		/// PE blend, the extra-texture passes, ModelTev for the chains the passes cannot do, the SRCCLR coverage pass and this
		/// frame's draw state.</summary>
		private static void DrawModel(GraphicsDevice gd, MtbmModel model, bool[] vis, RenderView v, bool xlu, int gameWatchCostume = -1, int healingSlot = -1, int healingSub = 0, bool metalLook = false)
        {
            try
            {
                NoteModel(model);
                _paint.MetalTint = metalLook ? MetalLook.Tint : null;
                if (gameWatchCostume >= 0)
                {
                    CssCostume.LoadGameWatchPalette(global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir));
                    var c = CssCostume.GameWatchColor(gameWatchCostume);
                    _paint.CostumeColor = new Vector3(c.R, c.G, c.B) / 255f;
                }
                _paint.HealingOverlay = Vector4.Zero;
                if (healingSlot >= 0 && MeleeHealingNative.Read(healingSlot, healingSub, out var healing) >= 0
                    && healing.Alive != 0 && MeleeCore.ReadStateSlot(healingSlot, out var displayed) >= 0
                    && healing.Generation == displayed.Generation && healing.Frame == displayed.Frame && healing.ColAnimId == 8 && (healing.ColorFlags & 1) != 0)
                {
                    uint rgba = healing.Rgba;
                    _paint.HealingOverlay = new Vector4((byte)rgba, (byte)(rgba >> 8), (byte)(rgba >> 16), (byte)(rgba >> 24)) / 255f;
                }
                ModelPainter.Draw(_paint, model, vis, xlu, ref v.Meshes, ref v.Tris);
            }
            finally { _paint.CostumeColor = null; _paint.HealingOverlay = Vector4.Zero; _paint.MetalTint = null; }
        }

		// ---------------------------------------------------------------- captures (lab oracle)

		private static void SaveCaptures(bool restored, double renderMs, int fighters)
		{
			string dir = _capDir, label = _capLabel;
			_capLabel = null;
			try
			{
				Directory.CreateDirectory(dir);
				var parts = new List<string>();
				void Save(RenderView v, string name)
				{
					if (v == null || v.Frame != _frame) return;
					if (v.Empty) { parts.Add($"{name}: EMPTY (the engine does not draw it) model {v.Tag}"); return; }
					string file = Path.Combine(dir, $"{label}_{name}.png");
					using (var fs = File.Create(file)) v.Rt.SaveAsPng(fs, v.Rt.Width, v.Rt.Height);
					parts.Add(string.Format(CultureInfo.InvariantCulture, "{0}: model {1}, RT {2}x{3}{4}, centre ({5:F2}, {6:F2}) u, {7} meshes, {8} tris, {9} items near -> {10} [{11}]",
						name, v.Tag, v.Rt.Width, v.Rt.Height, v.Low != null ? $" (pixel {v.Low.Width}x{v.Low.Height})" : "", v.CxU, v.CyU, v.Meshes, v.Tris, v.NearItems, Path.GetFileName(file), v.LightInfo));
				}
				for (int i = 0; i < FighterViews.Length; i++) Save(FighterViews[i], "slot" + i);
				for (int i = 0; i < _itemViewsUsed; i++) Save(ItemViews[i], $"item{ItemViews[i].ItemUid}_k{ItemViews[i].ItemKind}");
				Log(string.Format(CultureInfo.InvariantCulture, "capture '{0}' frame {1}: zoom {2:F2}, {3} fighter(s), render {4:F3} ms, state restored {5}; unavailable: {6}; {7}",
					label, _frame, Main.GameViewMatrix.Zoom.X, fighters, renderMs, restored, UnavailableReason(Main.LocalPlayer) ?? "no", string.Join("; ", parts)));
				_compositePath = Path.Combine(dir, $"{label}_screen.png");
			}
			catch (Exception e)
			{
				WarnOnce("cap", "capture failed: " + e.Message);
			}
		}

		/// <summary>LAB: a capture requested while nothing is drawn in 3D: the composed screen only, and why.</summary>
		private static void SaveScreenOnly()
		{
			string dir = _capDir, label = _capLabel;
			_capLabel = null;
			try
			{
				Directory.CreateDirectory(dir);
				Log($"capture '{label}' frame {_frame}: no 3D view this frame; shown as the Terraria player: {UnavailableReason(Main.LocalPlayer) ?? "no"}");
				_compositePath = Path.Combine(dir, $"{label}_screen.png");
			}
			catch (Exception e)
			{
				WarnOnce("cap", "capture failed: " + e.Message);
			}
		}

		/// <summary>The composed frame (world + 3D + bubble + fireball), read once per capture. Never every frame (it allocates).</summary>
		private static void OnPostDraw(GameTime gameTime)
		{
			_inDraw = false;
			RestoreBuffDrawFlags();
			string path = _compositePath;
			if (path == null) return;
			_compositePath = null;
			try
			{
				GraphicsDevice gd = Main.instance.GraphicsDevice;
				int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
				var data = new Color[w * h];
				gd.GetBackBufferData(data);
				for (int i = 0; i < data.Length; i++) data[i].A = 255;
				using var tex = new Texture2D(gd, w, h);
				tex.SetData(data);
				using var fs = File.Create(path);
				tex.SaveAsPng(fs, w, h);
			}
			catch (Exception e)
			{
				WarnOnce("comp", "screen capture failed: " + e.Message);
			}
		}
	}
}
