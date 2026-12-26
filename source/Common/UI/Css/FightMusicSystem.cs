// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// U16, the music of fights: Terraria's music (the default, as before) or a Melee song from the user's own disc, picked in
	/// the Melee menu's Custom Rules (Smash and Terraria songs listed apart) and kept in CssConfig. The one owner of the fight
	/// song: it decides (FightMusicRules), sequences (FightMusicMixer) and plays (CssMusic + HpsStream, the menu song's own
	/// decoder and stream, read from Engine Config > Melee Files Dir at run time; nothing of the game is in the mod).
	///
	///  - A fight is a match of an original Melee mode (Melee: Stock / Time, Special Melee: Stamina) started from the Melee menu
	///    with a stage (FightMusicRules.IsFight; user decision G13/U16). Terrasmash, with or without the key-G arena, keeps
	///    Terraria's music for now.
	///  - Another owner always wins at once: the Melee menus and character screen (their menu song), the stage select, the
	///    match end's freeze (GAME!: Melee stops the music; the results' fanfare) and leaving the world. The song stops there
	///    and starts again when the fight goes on (Random keeps its pick until the anchor goes away).
	///  - Terraria is silenced (newMusic = 0, music boxes held off) from the moment the song is wanted until it has faded out,
	///    and the song starts only once Terraria's music is quiet: never two songs at once.
	///  - Terraria's boss music beats the fight's song (user decision G13/U16); events (invasions, moons) do not. Boss
	///    Rush lets the player choose: <see cref="SongBeatsBossMusic"/> is its hook.
	///  - Terraria's music volume (x Fight Music Volume x the stage song's loudness gain) and the window's focus apply as for the menu song.
	///    The gain only turns a fight song down toward the menu song. The menu, the victory fanfares and General - Volume stay as they are.
	///    The menu song and every fight song on the disc are measured in the background from mod load (and again when the
	///    character screen opens), one at a time. A song that is still unmeasured fades in from 1, as before.
	///  - A missing or damaged song falls back to the Terraria side of the choice (its track, or Automatic) for the rest of
	///    that fight, said once in the chat and in client.log: never an accidental silence.
	/// </summary>
	public sealed class FightMusicSystem : ModSystem
	{
		/// <summary>Terraria's wind ambience slot (UpdateAudio's track 45), like rain (28) an ambient cue, not music.</summary>
		private const int WindAmbientTrack = 45;

		private static Mod _mod;
		private static readonly FightMusicMixer Mixer = new();
		private static readonly Random Rng = new();
		private static readonly HashSet<string> Said = new(StringComparer.OrdinalIgnoreCase);
		private static readonly FightMusicChoice Choice = new();
		private static string _resolvedFor;   // the SmashSong the fight's song was resolved for
		/// <summary>
		/// br-music-font: the Boss Rush's song of the run (the pick, the previous song, whether it stops at its loop point). Its "song choice"
		/// is the run, never the boss or the round (the hotfix made each boss a new choice: the song restarted with every boss).
		/// </summary>
		private static readonly BossRushSongRun BossRushRun = new();
		private static CssMusic _song;
		private static bool _fightSeen, _resolved, _fightFailed, _terrariaBoss, _quit;
		private static string _fightFile;
		private static FightMusicPlan _plan;
		private static int _forcedTrack;
		private static List<FightSong> _terrariaCatalog;

		private static readonly HashSet<int> BossTracks = new()
		{
			MusicID.Boss1, MusicID.Boss2, MusicID.Boss3, MusicID.Boss4, MusicID.Boss5, MusicID.Plantera, MusicID.LunarBoss,
			MusicID.QueenSlime, MusicID.EmpressOfLight, MusicID.DukeFishron, MusicID.Deerclops, MusicID.OtherworldlyBoss1,
			MusicID.OtherworldlyBoss2, MusicID.OtherworldlyLunarBoss, MusicID.OtherworldlyPlantera, MusicID.OtherworldlyWoF,
		};

		/// <summary>MusicID entries that are not songs to fight to (title and menu themes, the rain ambience).</summary>
		private static readonly HashSet<string> NotFightMusic = new()
		{
			nameof(MusicID.Title), nameof(MusicID.MenuMusic), nameof(MusicID.ConsoleMenu), nameof(MusicID.RainSoundEffect),
		};

		/// <summary>A fight is on: an original Melee mode's match with its arena anchor (not Terrasmash, not its key-G arena).</summary>
		public static bool FightOn
			=> FightMusicRules.IsFight(Main.gameMenu, MeleeModes.AnchorActive, TerrasmashSystem.Plan != null, TerrasmashSystem.Mode);

		/// <summary>
		/// Boss Rush sets this for its own run and clears it on end/reset. True selects Smash and lets it beat boss music;
		/// false selects Terraria. Other modes retain the saved source choice and Terraria boss priority.
		/// </summary>
		public static bool SongBeatsBossMusic;

		/// <summary>Another owner has the music now: a Melee menu or screen, the stage select, the match end's freeze.</summary>
		private static bool OtherOwner
			=> Main.gameMenu || CssSystem.IsOpen || CssSystem.OwnsMusic || CssMatchStart.ScreenOpen || StageSelectSystem.IsOpen || ResultsSystem.Frozen;

		private static void Log(string s) => _mod?.Logger.Info("[music] " + s);

		/// <summary>A fallback the player should know about: once per key, in client.log and in the chat.</summary>
		private static void SayOnce(string key, string s)
		{
			if (!Said.Add(key))
				return;
			Log(s);
			if (!Main.dedServ && !Main.gameMenu)
				Main.NewText("Fight music: " + s, Color.Orange);
		}

		// ---------------------------------------------------------------- lifecycle

		public override void Load()
		{
			_mod = Mod;
			if (Main.dedServ)
				return;
			On_Main.UpdateAudio += HoldMusicBoxes;
			On_Main.UpdateAudio_DecideOnNewMusic += AfterDecide;
			On_Main.UpdateAudio_DecideOnTOWMusic += AfterDecideTow;
		}

		public override void PostSetupContent()
		{
			if (Main.dedServ)
				return;
			PremeasureSongs();
		}

		public override void Unload()
		{
			if (!Main.dedServ)
			{
				On_Main.UpdateAudio -= HoldMusicBoxes;
				On_Main.UpdateAudio_DecideOnNewMusic -= AfterDecide;
				On_Main.UpdateAudio_DecideOnTOWMusic -= AfterDecideTow;
			}
			ResetFight();
			SongLoudnessSession.Shared.Stop(); // cancel the measure thread and join it (bounded)
			_terrariaCatalog = null;
			_mod = null;
		}

		public override void OnWorldLoad()
		{
			_quit = false;
			ResetFight();
		}

		public override void OnWorldUnload() => ResetFight();

		/// <summary>Save and exit: dispose the fight song on this thread and do not start it again. The world's unload can run on the save worker, which only queues a dispose.</summary>
		internal static void StopForQuit()
		{
			_quit = true;
			ResetFight(deferDisposal: false);
		}

		/// <summary>Stops the song and forgets the fight (world change, unload). The dispose waits for the main thread unless <paramref name="deferDisposal"/> is false.</summary>
		private static void ResetFight(bool deferDisposal = true)
		{
			StopNow(deferDisposal: deferDisposal);
			ForgetResolution();
			_fightSeen = false;
			_terrariaBoss = false;
			_plan = FightMusicPlan.TerrariaAsUsual;
			_forcedTrack = 0;
		}

		private static void StopNow(bool deferDisposal = false)
		{
			// World unload can run on a save worker. Capture this song, not a future session's song.
			CssMusic song = _song;
			_song = null;
			if (song != null)
			{
				if (deferDisposal) Main.QueueMainThreadAction(song.Dispose);
				else song.Dispose();
			}
			Mixer.Abort();
		}

		/// <summary>
		/// CssSystem is about to start its menu song (the mode menu or the character screen opened, possibly in the middle of a
		/// fight through /meleecss): the fight song stops now, not one frame later. The fight's pick is kept.
		/// </summary>
		internal static void YieldToScreen()
		{
			if (_song == null && Mixer.State == FightMusicMixer.Phase.Off)
				return;
			Log("fight song stopped: a Melee screen took the music");
			StopNow();
		}

		private static void ForgetResolution()
		{
			_resolved = false;
			_resolvedFor = null;
			_fightFile = null;
			_fightFailed = false;
			BossRushRun.Forget();
		}

		/// <summary>The fight's song was resolved as the Boss Rush's (its choice key): it follows the run's own rules.</summary>
		private static bool BossRushResolved => _resolved && string.Equals(_resolvedFor, BossRushSongRun.ChoiceKey, StringComparison.Ordinal);

		// ---------------------------------------------------------------- the choice (CssConfig; the Melee menu edits it)

		private static FightMusicChoice ReadChoice(CssConfig cfg, FightMusicChoice into)
		{
			into.Smash = cfg?.SmashMusicInFights == true;
			into.SmashSong = cfg?.SmashFightSong ?? "";
			into.TerrariaSong = cfg?.TerrariaFightSong ?? 0;
			return into;
		}

		private static string FilesDir()
		{
			return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir);
		}

		private static bool OnDisc(string dir, string file)
		{
			try
			{
				return File.Exists(Path.Combine(dir, file));
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>The music rows of the Melee menu's Custom Rules: the saved choice, the Melee songs this disc has, Terraria's tracks.</summary>
		internal static FightMusicMenu MenuFromConfig()
		{
			string dir = FilesDir();
			List<FightSong> smash = SmashSongsOnDisc();
			Log($"Custom Rules music: {smash.Count - 1} of {SmashFightSongs.All.Length} Melee songs found in {dir}; {TerrariaCatalog().Count - 1} Terraria tracks");
			return new FightMusicMenu(ReadChoice(CssConfig.Get, new FightMusicChoice()), smash, TerrariaCatalog());
		}

		/// <summary>Random first, then the Melee songs this disc has (Custom Rules' Smash list; hotfix-bossrush item 4: Boss Rush's songs page too).</summary>
		internal static List<FightSong> SmashSongsOnDisc()
		{
			string dir = FilesDir();
			var smash = new List<FightSong> { FightSong.SmashRandom };
			foreach (FightSong s in SmashFightSongs.All)
				if (OnDisc(dir, s.File))
					smash.Add(s);
			return smash;
		}

		/// <summary>The Melee menu closed: its Music choice goes to CssConfig and to disk (ModConfig.SaveChanges) when it changed.</summary>
		internal static void SaveChoice(FightMusicChoice c)
		{
			CssConfig cfg = CssConfig.Get;
			if (cfg == null || c == null || ReadChoice(cfg, new FightMusicChoice()).SameAs(c))
				return;
			cfg.SmashMusicInFights = c.Smash;
			cfg.SmashFightSong = c.SmashSong ?? "";
			cfg.TerrariaFightSong = Math.Max(0, c.TerrariaSong);
			try
			{
				var result = cfg.SaveChanges(null, null, true, false);
				Log($"music choice saved: {c} ({result})");
			}
			catch (Exception e)
			{
				Log($"music choice {c} applies to this session only: the config could not be saved ({e.GetType().Name}: {e.Message})");
			}
		}

		/// <summary>Terraria's own tracks (MusicID), Automatic first; title and menu themes and the rain ambience left out.</summary>
		private static List<FightSong> TerrariaCatalog()
		{
			if (_terrariaCatalog != null)
				return _terrariaCatalog;
			var list = new List<FightSong>();
			foreach (FieldInfo f in typeof(MusicID).GetFields(BindingFlags.Public | BindingFlags.Static))
			{
				if (!f.IsLiteral || f.FieldType != typeof(short) || NotFightMusic.Contains(f.Name))
					continue;
				int id = (short)f.GetRawConstantValue();
				if (id > 0 && id < MusicID.Count)
					list.Add(FightSong.Terraria(id, FightMusicRules.PrettyMusicName(f.Name), f.Name.StartsWith("Otherworld", StringComparison.Ordinal) ? "Terraria: Otherworld" : "Terraria"));
			}
			list.Sort((a, b) => a.MusicId.CompareTo(b.MusicId));
			list.Insert(0, FightSong.TerrariaAutomatic);
			return _terrariaCatalog = list;
		}

		// ---------------------------------------------------------------- every frame (the UI update runs while paused too)

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			try
			{
				Frame();
			}
			catch (Exception e)
			{
				// Nothing may escape UpdateUI: the song stops and this fight falls back to Terraria's music.
				Log("fight music stopped: " + e);
				StopNow();
				_fightFailed = true;
			}
		}

		private static void Frame()
		{
			if (_quit)
			{
				if (_song != null)
					StopNow(deferDisposal: false);
				return;
			}
			SongLoudnessSession.Shared.Flush();
			CssConfig cfg = CssConfig.Get;
			bool fight = FightOn;
			if (!fight && _fightSeen)
				ForgetResolution();          // the fight is over: the next one resolves again (Random picks anew)
			_fightSeen = fight;
			bool owned = OtherOwner;
			FightMusicChoice choice = ReadChoice(cfg, Choice);
			// Boss Rush owns the source choice for its run; hotfix-bossrush (items 3 and 4): and its own songs (Boss Rush Rules > Smash
			// Songs, Final Destination by default). br-music-font: the choice is the RUN (BossRushSongRun.ChoiceKey), not the boss: a new
			// boss or round changes nothing here, so the song keeps playing; it changes only when it ends (PumpSong).
			if (TerrasmashSystem.Mode == TerrasmashMode.BossRush)
				BossRushSongRun.Choose(choice, SongBeatsBossMusic);

			PumpSong(cfg);

			if (FightMusicRules.ResolutionStale(_resolved, _resolvedFor, choice.SmashSong))
			{
				// The Smash song changed during this fight (Mod Configuration): resolve again; the old song stops at once and
				// the mixer starts the new one (a source switched to Terraria fades out through the plan instead).
				ForgetResolution();
				if (_song != null && choice.Smash)
					StopNow();
			}
			if (fight && !owned && choice.Smash && !_resolved)
				Resolve(choice);

			_plan = FightMusicRules.Plan(fight && !owned, choice, _terrariaBoss, !SongBeatsBossMusic, _fightFailed || _fightFile == null);
			_forcedTrack = _plan == FightMusicPlan.TerrariaSong ? ValidTrack(choice.TerrariaSong) : 0;

			FightMusicMixer.Act act = Mixer.Step(new FightMusicMixer.Frame
			{
				WantSong = _plan == FightMusicPlan.SmashSong,
				HardStop = owned,
				TerrariaLevel = TerrariaLevel(),
				SongGone = _song == null,
			});
			if ((act & FightMusicMixer.Act.StopNow) != 0)
			{
				Log("fight song stopped: " + (Main.gameMenu ? "the world closed" : ResultsSystem.Frozen ? "the match end" : "a Melee screen took the music"));
				_song?.Dispose();
				_song = null;
			}
			if ((act & FightMusicMixer.Act.FadeOut) != 0 && _song != null)
			{
				Log("fight song fades out: " + (!fight ? "the fight is over" : _terrariaBoss ? "Terraria's boss music first" : "the choice changed"));
				_song.FadeOut(FightMusicMixer.FadeFrames);
			}
			if ((act & FightMusicMixer.Act.Start) != 0)
				StartSong(cfg);
		}

		/// <summary>The Melee song of this fight: the chosen file if the disc has it, or a random one of those it has.</summary>
		private static void Resolve(FightMusicChoice choice)
		{
			_resolved = true;
			_resolvedFor = choice.SmashSong ?? "";
			if (BossRushResolved)
			{
				ResolveBossRush();
				return;
			}
			string dir = FilesDir();
			var available = new List<string>();
			int pool = string.IsNullOrEmpty(choice.SmashSong) ? SmashFightSongs.RandomPool : SmashFightSongs.All.Length;
			for (int i = 0; i < pool && i < SmashFightSongs.All.Length; i++)
				if (OnDisc(dir, SmashFightSongs.All[i].File))
					available.Add(SmashFightSongs.All[i].File);
			_fightFile = FightMusicRules.Resolve(choice, available, Rng.Next);
			if (_fightFile != null)
			{
				Log($"fight song: {SmashFightSongs.TitleOf(_fightFile)} ({_fightFile}){(string.IsNullOrEmpty(choice.SmashSong) ? $", Random among {available.Count}" : "")}");
				WarmSong(_fightFile);
			}
			else if (string.IsNullOrEmpty(choice.SmashSong))
				SayOnce("none:" + dir, $"no Melee song found in {dir} (Engine Config > Melee Files Dir): Terraria's music plays instead.");
			else
				SayOnce("missing:" + Path.Combine(dir, choice.SmashSong), $"{choice.SmashSong} is not in {dir}: Terraria's music plays instead.");
		}

		/// <summary>
		/// hotfix-bossrush (items 3 and 4), br-music-font: the song of the run (FightMusicRules.PickBossRushSong): Random among the Random
		/// pool's songs the disc has, or one of the chosen songs the disc has; called for the run's first song and each time a song
		/// ends, never giving the song that just ended when another can play.
		/// </summary>
		private static void ResolveBossRush()
		{
			string dir = FilesDir();
			var pool = new List<string>();
			var onDisc = new List<string>();
			for (int i = 0; i < SmashFightSongs.All.Length; i++)
			{
				if (!OnDisc(dir, SmashFightSongs.All[i].File))
					continue;
				onDisc.Add(SmashFightSongs.All[i].File);
				if (i < SmashFightSongs.RandomPool)
					pool.Add(SmashFightSongs.All[i].File);
			}
			SongPicks picks = global::MeleeTerraria.Common.BossRush.BossRushSystem.RunSongs ?? new SongPicks();
			_fightFile = BossRushRun.Pick(picks, pool, onDisc, Rng.Next);
			if (_fightFile != null)
			{
				Log($"boss rush song: {SmashFightSongs.TitleOf(_fightFile)} ({_fightFile}), " +
				    (picks.Random ? $"Random among {pool.Count}" : $"from the chosen {picks}") +
				    (BossRushRun.EndsAtLoop ? "; the next one comes when it ends" : "; the only song: it loops"));
				WarmSong(_fightFile);
			}
			else
				SayOnce("bossrush:" + dir + ":" + picks.FilesField, $"none of the Boss Rush songs ({picks}) is in {dir} (Engine Config > Melee Files Dir): Terraria's music plays instead.");
		}

		private static void StartSong(CssConfig cfg)
		{
			WarmSong(_fightFile);
			_song?.Dispose();
			string why = null;
			_song = _fightFile == null ? null : CssMusic.TryOpen(Path.Combine(FilesDir(), _fightFile), out why);
			if (_song == null)
			{
				SayOnce("open:" + _fightFile, $"{_fightFile ?? "the song"} could not be read ({why ?? "no file"}): Terraria's music plays instead.");
				_fightFailed = true;
				Mixer.Abort();
				return;
			}
			_song.EndAtLoop = BossRushResolved && BossRushRun.EndsAtLoop;   // br-music-font: one pass to the loop point, then the next song
			_song.Play(Volume(cfg));
			if (_song.Failure != null)
			{
				SayOnce("play:" + _song.Path, $"{_fightFile} could not play ({_song.Failure}): Terraria's music plays instead.");
				_song.Dispose();
				_song = null;
				_fightFailed = true;
				Mixer.Abort();
				return;
			}
			Log($"fight song plays: {SmashFightSongs.TitleOf(_fightFile)} ({_song.Path}, {_song.Stream.SampleRate} Hz, {_song.Stream.Channels} ch, loops at block {_song.Stream.LoopBlock}); Terraria's music waited {Mixer.Waited} frame(s)");
		}

		private static void PumpSong(CssConfig cfg)
		{
			if (_song == null)
				return;
			_song.Update(Volume(cfg), Main.hasFocus || Main.instance.IsActive);
			if (_song.Failure != null)
			{
				SayOnce("play:" + _song.Path, $"{Path.GetFileName(_song.Path)} stopped ({_song.Failure}): Terraria's music plays instead.");
				_song.Dispose();
				_fightFailed = true;
			}
			if (_song.Finished)
				_song = null;
			else if (_song.PassEnded && BossRushResolved)
			{
				// br-music-font: the song played through to its loop point (or ended): the next one of the choice, at once, no fade (the
				// fight-music owner stays in Playing; the Terraria music stays silent)
				string ended = _fightFile;
				ResolveBossRush();
				Log($"boss rush song ended: {SmashFightSongs.TitleOf(ended)}; next: {(_fightFile != null ? SmashFightSongs.TitleOf(_fightFile) : "none can play")}");
				StartSong(cfg);
			}
		}

		/// <summary>
		/// g71b: queue the menu song and every fight song the disc has (plus the configured fight song and the Boss Rush
		/// picks). Returns at once. A song that starts before its reading is ready still fades in from 1.
		/// </summary>
		internal static void PremeasureSongs()
		{
			try
			{
				var paths = new List<string>();
				var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				string menu = MenuSongName();
				string reference = SongLoudness.ReferencePath(menu, ConvertedDir(), MenuFilesDir());
				if (reference == null)
					SongLoudnessSession.Shared.LogOnce("menu-ref:" + menu, "song loudness: menu song " + menu + " was not found; fight songs stay at gain 1");
				AddSong(paths, seen, reference);
				string dir = FilesDir();
				foreach (FightSong s in SmashFightSongs.All)
					if (!string.IsNullOrEmpty(s.File) && OnDisc(dir, s.File))
						AddSong(paths, seen, Path.Combine(dir, s.File));
				string chosen = null;
				try { chosen = CssConfig.Get?.SmashFightSong; }
				catch (Exception) { chosen = null; }
				if (!string.IsNullOrEmpty(chosen) && OnDisc(dir, chosen))
					AddSong(paths, seen, Path.Combine(dir, chosen));
				try
				{
					SongPicks picks = global::MeleeTerraria.Common.BossRush.BossRushSystem.Rules?.Songs;
					if (picks != null)
						foreach (string f in picks.Files)
							if (OnDisc(dir, f))
								AddSong(paths, seen, Path.Combine(dir, f));
				}
				catch (Exception) { }
				SongLoudnessSession session = SongLoudnessSession.Shared;
				session.Use(SongLoudness.CacheFile(Main.SavePath), Log);
				session.Premeasure(paths, true);
			}
			catch (Exception e)
			{
				SongLoudnessSession.Shared.LogOnce("premeasure", "song loudness: " + e.GetType().Name + "; gain 1");
			}
		}

		private static void AddSong(List<string> paths, HashSet<string> seen, string path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return;
			if (seen.Add(SongLoudness.Key(path)))
				paths.Add(path);
		}

		/// <summary>
		/// g71: queue a loudness reading for this fight song and for the menu song. The decode itself is off this thread.
		/// A missing menu song leaves the fight song at gain 1. The song jumps ahead of the premeasure backlog.
		/// </summary>
		private static void WarmSong(string file)
		{
			if (string.IsNullOrEmpty(file))
				return;
			try
			{
				SongLoudnessSession session = SongLoudnessSession.Shared;
				session.Use(SongLoudness.CacheFile(Main.SavePath), Log);
				string menu = MenuSongName();
				string reference = SongLoudness.ReferencePath(menu, ConvertedDir(), MenuFilesDir());
				if (reference == null)
					session.LogOnce("menu-ref:" + menu, "song loudness: menu song " + menu + " was not found; fight songs stay at gain 1");
				session.Arm(Path.Combine(FilesDir(), file), reference);
			}
			catch (Exception e)
			{
				SongLoudnessSession.Shared.LogOnce("warm", "song loudness: " + e.GetType().Name + "; gain 1");
			}
		}

		private static string MenuSongName()
		{
			try
			{
				string file = AssetsConfig.Get?.MenuSongFile;
				return string.IsNullOrWhiteSpace(file) ? SongLoudness.DefaultMenuFile : file;
			}
			catch (Exception)
			{
				return SongLoudness.DefaultMenuFile;
			}
		}

		private static string ConvertedDir()
		{
			try { return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Css(AssetsConfig.Get?.ConvertedFilesFolder); }
			catch (Exception) { return null; }
		}

		/// <summary>The folder the menu song is read from. An empty Engine Config resolves to the data-root files folder.</summary>
		private static string MenuFilesDir()
		{
			try { return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir); }
			catch (Exception) { return null; }
		}

		private static float FightLoudness()
		{
			if (_song == null)
				return 1f;
			try { return SongLoudnessSession.Shared.FadeFrame(_song.Path, MenuSongName()); }
			catch (Exception e)
			{
				SongLoudnessSession.Shared.LogOnce("gain", "song loudness: " + e.GetType().Name + "; gain 1");
				return 1f;
			}
		}

		// Stage and fight songs only: the menu song and the victory fanfares never call this.
		// General - Volume (SongGain) and the out-fade still multiply inside CssMusic, on Play and every Step.
		private static float Volume(CssConfig cfg)
			=> SongLoudness.WithSlider(Main.musicVolume * (cfg?.FightMusicVolume ?? 1f), FightLoudness());

		/// <summary>
		/// The loudest Terraria song that is playing (music tracks only, not the rain and wind ambience) at Terraria's music
		/// volume. Read only while the mixer waits to start the song (a fade value of a track that never played is not sound).
		/// </summary>
		private static float TerrariaLevel()
		{
			if (Mixer.State != FightMusicMixer.Phase.Off && Mixer.State != FightMusicMixer.Phase.WaitForTerraria)
				return 0f;
			float[] fade = Main.musicFade;
			float max = 0f;
			for (int i = 1; i < fade.Length; i++)
				if (i != MusicID.RainSoundEffect && i != WindAmbientTrack && fade[i] > max && Main.audioSystem?.IsTrackPlaying(i) == true)
					max = fade[i];
			return max * Main.musicVolume;
		}

		private static int ValidTrack(int id)
		{
			if (id > 0 && id < Main.musicFade.Length)
				return id;
			SayOnce("track:" + id, $"Terraria track {id} does not exist: Terraria picks its music as usual.");
			return 0;
		}

		private static bool IsBossMusic(int id) => BossTracks.Contains(id) || id >= MusicID.Count && Main.CurrentFrameFlags.AnyActiveBossNPC;

		// ---------------------------------------------------------------- detours

		/// <summary>After Terraria picks its music: notes boss music, then silences it for the Melee song or sets the picked track.</summary>
		private static void Override()
		{
			if (Main.gameMenu)
				return;
			_terrariaBoss = IsBossMusic(Main.newMusic);
			if (Mixer.SilenceTerraria)
				Main.newMusic = 0;
			else if (_plan == FightMusicPlan.TerrariaSong && _forcedTrack > 0)
				Main.newMusic = _forcedTrack;
		}

		private static void AfterDecide(On_Main.orig_UpdateAudio_DecideOnNewMusic orig, Main self)
		{
			orig(self);
			Override();
		}

		private static void AfterDecideTow(On_Main.orig_UpdateAudio_DecideOnTOWMusic orig, Main self)
		{
			orig(self);
			Override();
		}

		/// <summary>
		/// Main.UpdateAudio applies a music box (worn, or placed nearby: musicBox2 / SceneMetrics.ActiveMusicBox) AFTER the
		/// music was decided, so it would play over the Melee song. While the song owns the music both are held at -1 for the
		/// call and given back afterwards, untouched: the box plays again once the song is gone.
		/// </summary>
		private static void HoldMusicBoxes(On_Main.orig_UpdateAudio orig, Main self)
		{
			if (Main.gameMenu || !Mixer.SilenceTerraria || Main.SceneMetrics == null)
			{
				orig(self);
				return;
			}
			int worn = Main.musicBox2, active = Main.SceneMetrics.ActiveMusicBox;
			Main.musicBox2 = -1;
			Main.SceneMetrics.ActiveMusicBox = -1;
			try
			{
				orig(self);
			}
			finally
			{
				if (Main.musicBox2 == -1)
					Main.musicBox2 = worn;
				if (Main.SceneMetrics.ActiveMusicBox == -1)
					Main.SceneMetrics.ActiveMusicBox = active;
			}
		}
	}
}
