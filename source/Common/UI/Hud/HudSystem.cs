// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// The Melee HUD in the game (docs/HUD_CONTROLS.md, "Implementacion"): owns the converted pictures (HudAssets), the
	/// per-slot state machines (HudPanel.cs) and the match timer, advances them ONE CALL PER MELEE FRAME (right after each
	/// engine step, EngineDriver.AfterStep, as the game's HUD procs run in the same frame as the fighters), and draws them
	/// from MeleeHUD.Draw. The numbers are the engine's (mtb_read_slot_match: Player_GetDamage, or Player_GetRemainingHP in
	/// stamina, and Player_GetStocks; mtb_read_state_slot for the fighter kind); with a DLL that has no damage modes, the
	/// float percent's integer part; without the engine, the C# fighter's percent and stocks (one tick per game update).
	/// </summary>
	public sealed class HudSystem : ModSystem
	{
		private static HudAssets _assets;
		private static string _assetsDir;
		private static HudSpriteBatchCanvas _canvas;
		private static readonly CssTerrariaFont Font = new();
		private static readonly SortedDictionary<int, HudPlayer> Players = new();
		private static readonly List<HudPlayer> Ordered = new();
		private static readonly HudClock Clock = new();
		private static readonly Random Rng = new();
		private static readonly int[] LastState = { -1, -1, -1, -1 };
		private static bool _newMatch = true, _engineTickedThisUpdate, _loggedAssets, _lastWasEngine, _creationPending;
		private static uint _lastCsharpTick = uint.MaxValue;

		private static readonly HudLayout DefaultLayout = HudLayout.Default();
		private static readonly Comparison<HudPlayer> ByPort = (a, b) => a.Slot.CompareTo(b.Slot);

		public static HudLayout Layout => _assets?.Layout ?? DefaultLayout;

		/// <summary>P1's slot changed hands in a match that goes on. <paramref name="joined"/>: a fighter took it, and his creation must not
		/// restart the others' panels. When P1 leaves (the Terrarian's start takes the stand-in out right after creating the partners),
		/// a creation still waiting for its first step is the new match's: the panels and the timer start over.</summary>
		internal static void ReleaseLocal(bool joined)
		{
			Remove(0);
			if (joined)
				_creationPending = false; // hud-release-joined
		}

		internal static void ReleaseFighter()
		{
			Players.Clear();
			Ordered.Clear();
			_newMatch = true;
			_engineTickedThisUpdate = _lastWasEngine = _creationPending = _timerOn = false;
			_lastCsharpTick = uint.MaxValue;
			_goStep = -1;
			Clock.Start(0);
			Array.Fill(LastState, -1);
			_portsKey = null;
		}

		public override void Load()
		{
			if (Main.dedServ)
				return;
			EngineDriver.AfterStep += OnAfterStep;
			EngineDriver.FighterCreating += OnFighterCreating;
			On_Main.DrawInvasionProgress += NoteInvasionBar;
		}

		private static void NoteInvasionBar(On_Main.orig_DrawInvasionProgress orig)
		{
			orig();
			if (Main.invasionProgress != -1 && Main.invasionProgressAlpha > 0f)
				BossBarClearance.NoteInvasion(Main.screenWidth, Main.screenHeight, Main.UIScaleMatrix.M22);
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= OnAfterStep;
			EngineDriver.FighterCreating -= OnFighterCreating;
			On_Main.DrawInvasionProgress -= NoteInvasionBar;
			DisposeAssets(now: true);
			Players.Clear();
			Ordered.Clear();
		}

		public override void OnWorldLoad()
		{
			Players.Clear();
			Ordered.Clear();
			_newMatch = true;
			_creationPending = false;
			_timerOn = false;
			_goStep = -1;
			Clock.Start(0);
			Array.Fill(LastState, -1);
			_portsKey = null;
		}

		public override void OnWorldUnload()
		{
			Players.Clear();
			Ordered.Clear();
			Clock.Start(0);
		}

		/// <summary>Assets and canvases replaced during a draw: disposed later, in the update phase (a texture FNA3D still has
		/// bound must not be freed under it; see HudAssets.Unbind).</summary>
		private static readonly List<IDisposable> Graveyard = new();

		private static void DisposeAssets(bool now = false)
		{
			if (_canvas != null)
				Graveyard.Add(_canvas);
			if (_assets != null)
				Graveyard.Add(_assets);
			_canvas = null;
			_assets = null;
			_assetsDir = null;
			if (now)
				FlushGraveyard();
		}

		private static void FlushGraveyard()
		{
			foreach (IDisposable d in Graveyard)
			{
				try { d.Dispose(); }
				catch (Exception) { /* best effort */ }
			}
			Graveyard.Clear();
		}

		/// <summary>The assets of the configured folder, started on a worker thread the first time (and when the folder changes).</summary>
		private static HudAssets Assets()
		{
			global::MeleeTerraria.Common.Configs.FirstRunNotice.ShowSetupIfMissing();
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Hud(HudConfig.Get?.ConvertedHudFolder);
			if (_assets == null || !string.Equals(_assetsDir, dir, StringComparison.OrdinalIgnoreCase))
			{
				DisposeAssets();
				_assetsDir = dir;
				_assets = new HudAssets(dir);
				_assets.BeginLoad();
				_loggedAssets = false;
			}
			return _assets;
		}

		/// <summary>A creation: decided after its first step (TickEngine), when MeleeModes.CarriedSlots says whether it only
		/// re-created the life in progress (a resync, a fighter change, an arena recovery: the panels and the timer go on) or
		/// started a fresh one (a new match, Terrasmash's respawn, a DLL without the modes exports: everything starts over).</summary>
		private static void OnFighterCreating(int kind) => _creationPending = true;

		// ------------------------------------------------------------------------------------------- engine slot -> Melee port

		private static readonly int[] PortBySlot = { 0, 1, 2, 3 };
		private static object _portsKey;
		private static int _portsSpawn = int.MinValue;
		private static readonly int[] Recorded = new int[HudPorts.Count];

		/// <summary>
		/// The Melee port (0..3) of engine slot <paramref name="slot"/> (agent:hud-fix; docs/VERIFY_hud_magnifier.md 1.5): the
		/// ONE map of the HUD and the magnifier, HudPorts.PortOfSlot over the plan the creation used (TerrasmashSystem.Plan, the
		/// one CpuDummies.ForCreation reads) and the creation's own record of each dummy's port (CpuDummies.PortOfSlot).
		/// Refreshed when the plan or the creation changes. Out of 0..3: the slot itself.
		/// </summary>
		public static int PortOf(int slot)
		{
			RefreshPorts();
			return slot >= 0 && slot < HudPorts.Count ? PortBySlot[slot] : slot;
		}

		private static void RefreshPorts()
		{
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			int spawn = EngineDriver.Session?.Spawns ?? -1;
			object key = (object)plan ?? PortBySlot;
			if (ReferenceEquals(key, _portsKey) && spawn == _portsSpawn)
				return;
			_portsKey = key;
			_portsSpawn = spawn;
			bool[] cpu = null;
			int[] kinds = null;
			if (plan != null)
			{
				cpu = new bool[HudPorts.Count];
				kinds = new int[HudPorts.Count];
				for (int p = 0; p < HudPorts.Count; p++)
				{
					cpu[p] = plan.Kinds[p] == PortKind.Cpu;
					kinds[p] = plan.CharKinds[p];
				}
			}
			for (int s = 0; s < HudPorts.Count; s++)
				Recorded[s] = CpuDummies.PortOfSlot(s);
			int[] map = HudPorts.PortOfSlot(cpu, kinds, Recorded, plan != null && plan.Port0IsTerrarian);
			bool changed = false;
			for (int s = 0; s < HudPorts.Count; s++)
			{
				changed |= PortBySlot[s] != map[s];
				PortBySlot[s] = map[s];
			}
			if (changed)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[hud] engine slot -> Melee port: " + HudPorts.Describe(map));
		}

		/// <summary>Player_GetPlayerSlotType of a PORT: CPU when the published match setup says so (N10 R3: HudPorts.SlotType,
		/// without the Ports copy).</summary>
		private static int PortType(int port) => HudPorts.SlotType(MeleeMatchSetup.Current, port);

		/// <summary>gm_80160854 for engine slot <paramref name="slot"/>: its port's colour index (grey 4 for a CPU port). The HUD's
		/// emblem and the magnifier's bubble and arrow both take it from here.</summary>
		public static int ColorIndexOfSlot(int slot)
		{
			int port = PortOf(slot);
			var plan = TerrasmashSystem.Plan;
			return HudMath.PortColorIndex(port, plan?.TeamOf[port] ?? 0, plan?.Teams == true, PortType(port));
		}

		/// <summary>N10: un_802FC9B4 for engine slot <paramref name="slot"/>, the frame of the player tag model (PlayerTagSystem): its
		/// PORT, team and slot type as <see cref="ColorIndexOfSlot"/> reads them; <paramref name="dummy"/> (a CPU dummy of the
		/// creation) is a CPU as well, as FighterDrawLayer's grey stand-in marker has it.</summary>
		public static float PlayerTagFrameOfSlot(int slot, bool dummy)
		{
			int port = PortOf(slot);
			var plan = TerrasmashSystem.Plan;
			int team = plan != null && port >= 0 && port < plan.TeamOf.Length ? plan.TeamOf[port] : 0;
			return HudPorts.TagFrame(port, dummy, MeleeMatchSetup.Current, plan?.Teams == true, team);
		}

		// ------------------------------------------------------------------------------------------- the timer's frame

		/// <summary>The engine step (0-based, since the creation) of the timer's first tick: the step the engine's start lock turns
		/// the input on (mtb_set_start_lock's go step: Melee VS's "GO", fn_8016B7F8) + GO's 40 frames; -1 = no lock armed (the
		/// countdown is off, an older DLL): the timer then starts with the select screen's HudVisible.</summary>
		private static int _goStep = -1, _goSpawn = -1;
		private static bool _timerOn;

		/// <summary>True from the timer's first tick of the match on (Melee's hud_enabled for fn_8016CD98).</summary>
		public static bool TimerRunning => _timerOn;

		/// <summary>The match timer after the last step, read only (other pieces, e.g. TIME's end: <see cref="TimeOut"/>).</summary>
		public static uint ClockSeconds => Clock.Seconds;
		public static int ClockUnk2C => Clock.Unk2C;
		public static bool ClockEnabled => Clock.Enabled;
		public static uint ClockFrameCount => Clock.FrameCount;

		/// <summary>gm_GetMatchOutcome's timer rule (HudClock.TimeOut) on the timer after the last step: TIME! at the next frame.</summary>
		public static bool TimeOut => Clock.TimeOut;

		private static void ArmTimer(EngineSession s)
		{
			_timerOn = false;
			_goStep = -1;
			_goSpawn = -1;
			int go = MeleeCore.HasStartLock ? MeleeCore.SetStartLock(-1) : 0;   // -1 queries the creation's lock (mtb.h)
			_goStep = HudClockRule.FirstTickStep(go);
			_goSpawn = _goStep >= 0 ? s.Spawns : -1;
		}

		/// <summary>Whether fn_8016CD98 runs in this step: from the step <see cref="_goStep"/> of the creation that armed the lock,
		/// else (no lock, or a re-creation before it) from the select screen's HudOn. Once on, on until the next match.</summary>
		private static bool TimerRuns(EngineSession s)
		{
			if (!_timerOn)
				_timerOn = HudClockRule.Runs(_goStep, _goSpawn, s.Spawns, s.State.Frame, CssMatchStart.HudVisible);
			return _timerOn;
		}

		// ------------------------------------------------------------------------------------------- ticking

		private static void OnAfterStep(Player p, EngineSession s)
		{
			try
			{
				TickEngine(s);
				_engineTickedThisUpdate = true;
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[hud] engine tick failed: " + e.Message);
			}
		}

		public override void PostUpdateEverything()
		{
			if (Main.dedServ)
				return;
			if (Graveyard.Count > 0)
				FlushGraveyard();
			if (_engineTickedThisUpdate)
			{
				_engineTickedThisUpdate = false;
				return;
			}
			Player player = Main.LocalPlayer;
			if (player == null || !player.active || EngineDriver.Active(player) || EngineDriver.CompanionsOnly)
				return;
			if (_lastCsharpTick == Main.GameUpdateCount)
				return;
			_lastCsharpTick = Main.GameUpdateCount;
			try
			{
				TickCSharp(player);
			}
			catch (Exception e)
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[hud] tick failed: " + e.Message);
			}
		}

		private static HudPlayer Get(int slot, out bool created)
		{
			created = false;
			if (!Players.TryGetValue(slot, out HudPlayer hp))
			{
				hp = new HudPlayer { Slot = slot };
				hp.Panel.Anims = Layout.NumAnims;
				hp.Panel.Rand = () => (float)Rng.NextDouble();
				Players[slot] = hp;
				created = true;
			}
			return hp;
		}

		private static void Remove(int slot)
		{
			Players.Remove(slot);
			LastState[slot] = -1;
		}

		/// <summary>
		/// Player_GetCostumeId of a PORT for its fighter: the published match setup's when that port plays this fighter, else
		/// the plan's (the select screen's Start), else 0; then the model's rule (HudPorts.ShownCostume: past the fighter's
		/// costume count it is 0, as fighter.c gives the model), so the icon is always this fighter's.
		/// </summary>
		private static int Costume(int port, int charKind)
		{
			int c = 0;
			PortBinding[] ports = MeleeMatchSetup.Current?.Ports;
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			if (ports != null && port >= 0 && port < ports.Length && HudPorts.SameFighter(ports[port].CharKind, charKind))
				c = ports[port].Costume;
			else if (plan != null && port >= 0 && port < plan.CharKinds.Length && HudPorts.SameFighter(plan.CharKinds[port], charKind))
				c = plan.Costumes[port];
			return HudPorts.ShownCostume(c, CssCostume.Count(charKind));
		}

		/// <summary>The stock mode b for the rules the engine got (ifStatus_802F6508): stocks and stamina are match_kind 1.</summary>
		private static int ModeFor(bool engineRules)
		{
			if (!engineRules)
				return 1;
			if (global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan?.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Time) return 1;
			return MeleeModes.AppliedRules == MatchRules.Smash || MeleeModes.AppliedRules == MatchRules.Stamina ? 0 : 1;
		}

		/// <summary>One Melee frame of the HUD procs for every slot the engine has.</summary>
		private static void TickEngine(EngineSession s)
		{
			if (s == null)
				return;
			bool modes = MeleeModesNative.TryBind();
			if (!_lastWasEngine)
				_newMatch = true;   // the C# fighter's panel was showing: start over with the engine's slots
			_lastWasEngine = true;
			if (_creationPending)
			{
				_creationPending = false;
				if (MeleeModes.CarriedSlots <= 0)
					_newMatch = true;   // a fresh life: a new match (or Terrasmash's respawn); a carried one goes on as it was
			}
			bool fresh = _newMatch;
			_newMatch = false;
			if (fresh)
			{
				Players.Clear();
				Array.Fill(LastState, -1);
				var mc = ModContent.GetInstance<ModesConfig>();
				int limit = MeleeModes.AppliedRules == MatchRules.Smash && !Results.ResultsSystem.SuddenDeathRunning ? Math.Clamp(MatchNumbers.TimeLimit(mc?.TimeLimitSeconds ?? 0), 0, 5999) : 0;
				Clock.Start((uint)limit);
				Clock.UpdateTimers();
				ArmTimer(s);
			}
			else if (TimerRuns(s))
				Clock.Tick();   // fn_8016CD98 runs from GO's end (hud_enabled); the engine does not run it
			bool bossRushStamina = TerrasmashSystem.Mode == TerrasmashMode.BossRush && BossRushSystem.StaminaMode;
			for (int slot = 0; slot < 4; slot++)
			{
				if (slot == 0 && s.LocalDetached) { Remove(0); continue; }
				if (MeleeCore.Hidden(slot)) { Remove(slot); continue; }   // R16: the phantom victim (NpcGrab) gets no panel
				MeleeModesNative.MtbSlotMatch sm = default;
				bool hasMatch = modes && MeleeModesNative.ReadSlotMatch(slot, out sm) >= 0;
				MtbFighterState st;
				bool hasState;
				if (slot == 0)
				{
					st = s.State;
					hasState = s.HasFighter;
				}
				else
					hasState = MeleeCore.ReadStateSlot(slot, out st) >= 0 && st.Exists != 0;
				// A human's slot spec can outlast its body during a KO.
				bool runLives = bossRushStamina && (slot == 0 || s.OtherSpec(slot)?.Human == true);
				int stocks = runLives ? BossRushSystem.LivesOf(slot) : hasMatch ? sm.StocksLeft : 1; // hud-run-lives
				if (runLives && !hasMatch) // hud-keep-ko-row
				{
					if (Players.TryGetValue(slot, out HudPlayer waiting))
						waiting.Stocks.Update(stocks);
					continue;
				}
				if (!hasMatch && !hasState)
				{
					Remove(slot);
					continue;
				}
				bool stamina = hasMatch && sm.FlagsB2 != 0;
				var read = new HudSlotRead
				{
					Value = hasMatch ? (stamina ? sm.HpLeft : sm.DamageInt) : (int)st.Percent,
					Stamina = stamina,
					Stocks = stocks,
					State = hasMatch ? sm.PlayerState : HudSlotDriver.StateAlive,
					StaminaDead = hasMatch && sm.StaminaDead != 0,
				};
				HudPlayer hp = Get(slot, out bool created);
				if (hasState)
				{
					hp.CharKind = st.CharKind;
					hp.ActiveFighterKind = st.FighterKind;
				}
				int port = PortOf(slot);
				hp.Slot = port;   // the panel's place and colour are the PORT's (HudPorts), the numbers the engine slot's
				hp.Costume = Costume(port, hp.CharKind);
				hp.ColorIndex = ColorIndexOfSlot(slot);
				if (created)
				{
					LastState[slot] = read.State;
					HudSlotDriver.Create(hp, read, ModeFor(hasMatch), Layout.NumAnims, FileHidden());
				}
				else
					HudSlotDriver.Step(hp, ref LastState[slot], read, ModeFor(hasMatch), Layout.NumAnims, FileHidden());
			}
		}

		private static bool[] _fileHidden;
		private static HudLayout _fileHiddenFor;

		private static bool[] FileHidden()
		{
			HudLayout l = Layout;
			if (_fileHiddenFor != l)
			{
				_fileHiddenFor = l;
				_fileHidden = new bool[HudStockRow.JointCount];
				for (int i = 0; l.Stock != null && i < l.Stock.Length && i < _fileHidden.Length; i++)
					_fileHidden[i] = l.Stock[i].Hidden;
			}
			return _fileHidden;
		}

		/// <summary>Without the engine: the C# fighter (one panel, slot 0), one tick per game update.</summary>
		private static void TickCSharp(Player player)
		{
			var mp = player.GetModPlayer<MeleePlayer>();
			if (_lastWasEngine)
				_newMatch = true;   // the engine's slots were showing: start over with the C# fighter
			_lastWasEngine = false;
			if (!mp.MeleeModeActive)
			{
				Players.Clear();
				_newMatch = true;
				return;
			}
			if (_newMatch)
			{
				Players.Clear();
				Clock.Start(0);
				_newMatch = false;
			}
			int value = (int)mp.Percent;
			int stocks = mp.Stocks;
			int mode = MeleePlayer.InfiniteStocks ? 1 : 0;
			HudPlayer hp = Get(0, out bool created);
			hp.CharKind = EngineDriver.WantedCharKind;
			hp.ActiveFighterKind = -1;
			hp.Costume = 0;
			hp.ColorIndex = HudMath.PortColorIndex(0, 0, false, HudMath.SlotHuman);
			var read = new HudSlotRead { Value = value, Stamina = false, Stocks = stocks, State = HudSlotDriver.StateAlive };
			if (created)
			{
				LastState[0] = read.State;
				HudSlotDriver.Create(hp, read, mode, Layout.NumAnims, FileHidden());
			}
			else
				HudSlotDriver.Step(hp, ref LastState[0], read, mode, Layout.NumAnims, FileHidden());
		}

		// ------------------------------------------------------------------------------------------- the stock icon elsewhere

		/// <summary>
		/// R14 correction 2 (FighterMapLayer): the stock icon picture of a fighter, the one the stock row draws (DrawStocks:
		/// HudMath.IconFrame of the character kind, the active form for Zelda/Sheik and the costume, through the layout's icon
		/// table), or null while the converted pictures are not there (still loading, no folder, a refused file). Game thread.
		/// </summary>
		public static Texture2D StockIcon(int charKind, int activeFighterKind, int costume)
		{
			HudAssets assets = Assets();
			if (!assets.Completed && !assets.TryComplete(Main.instance.GraphicsDevice))
				return null;
			HudLayout l = assets.Layout;
			int f = (int)HudMath.IconFrame(charKind, activeFighterKind, costume);
			return l.IconFramePicture != null && f >= 0 && f < l.IconFramePicture.Length ? assets.Get($"stock/icon/{l.IconFramePicture[f]}") : null;
		}

		/// <summary>The stock icon (null while the pictures are missing) and the port colour the HUD has for engine slot
		/// <paramref name="slot"/>; false when the HUD has no panel for that slot.</summary>
		public static bool TryStockIconOfSlot(int slot, out Texture2D icon, out HudColor port)
		{
			icon = null;
			port = default;
			if (!Players.TryGetValue(slot, out HudPlayer hp))
				return false;
			icon = StockIcon(hp.CharKind, hp.ActiveFighterKind, hp.Costume);
			port = HudMath.PortColor(hp.ColorIndex);
			return true;
		}

		// ------------------------------------------------------------------------------------------- drawing

		/// <summary>The game area the HUD camera fills: the viewport contract's content rectangle (16:9 or 4:3, CameraConfig.Aspect;
		/// agent:g6-camera-viewport), the same one the camera, the magnifier and the bars use.</summary>
		public static HudView View(int screenW, int screenH)
		{
			PixelRect r = global::MeleeTerraria.Common.Camera.MeleeCameraSystem.ContentRectFor(screenW, screenH);
			if (r.Width <= 0 || r.Height <= 0)
				r = new PixelRect(0, 0, screenW, screenH);
			return new HudView(r.X, r.Y, r.Width, r.Height);
		}

		/// <summary>Runs before any interface layer draws: only a boss bar drawn in THIS frame raises the panels.</summary>
		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers) => BossBarClearance.Reset();

		/// <summary>From MeleeHUD.Draw, inside the interface layer's SpriteBatch (UI or None scale type: both are handled).</summary>
		public static void Draw(SpriteBatch sb)
		{
			HudAssets assets = Assets();
			GraphicsDevice gd = Main.instance.GraphicsDevice;
			if (!assets.Completed)
				assets.TryComplete(gd);
			if (assets.Completed && !_loggedAssets)
			{
				_loggedAssets = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[hud] " + assets.Summary);
				foreach (string r in assets.Refused)
					ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[hud]   refused " + r);
				// Panels made before the layout arrived take its animations now.
				foreach (HudPlayer p in Players.Values)
					p.Panel.Anims = assets.Layout.NumAnims;
			}
			if (Players.Count == 0 && !Clock.Enabled)
				return;
			_canvas ??= new HudSpriteBatchCanvas(sb, gd, assets, Font);
			// The real backbuffer, whatever the layer did to Main.screenWidth: an InterfaceScaleType.UI layer runs with
			// PlayerInput.SetZoom_UI (Main.screenWidth / Height divided by the UI scale) and Main.UIScaleMatrix; a None layer
			// with the original size and the identity. The batch's scale is told apart by that ratio.
			PresentationParameters pp = gd.PresentationParameters;
			int bw = pp.BackBufferWidth > 0 ? pp.BackBufferWidth : Main.screenWidth;
			int bh = pp.BackBufferHeight > 0 ? pp.BackBufferHeight : Main.screenHeight;
			_canvas.SetMatrixScale(HudPainter.LayerScale(bw, Main.screenWidth, Main.UIScaleMatrix.M11));
			Ordered.Clear();
			Ordered.AddRange(Players.Values);
			Ordered.Sort(ByPort);   // the game makes and draws the panels in player (port) order
			var placement = HudConfig.Get?.PanelPlacement == HudConfig.HudPanelPlacement.ByPlayerCount
				? HudPainter.Placement.ByPlayerCount : HudPainter.Placement.Versus;
			HudView view = View(bw, bh);
			float lift = HudPainter.PanelLift(assets.Layout, view, Ordered, placement, BossBarClearance.Take());   // above a boss life bar
			var (barLeft, barTop) = BossBarClearance.TakeInvasion();
			lift = Math.Max(lift, HudPainter.CornerLift(assets.Layout, view, Ordered, placement, barLeft, barTop)); // oo6-lift
			HudPainter.Draw(_canvas, assets.Layout, view, Ordered, Clock, placement, lift);
		}
	}
}
