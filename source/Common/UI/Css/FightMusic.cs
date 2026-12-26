// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>One song of a fight-music catalog: a Melee .hps of the user's own disc, or a Terraria music id.</summary>
	public readonly struct FightSong
	{
		/// <summary>Smash: the .hps file name ("" = Random). Terraria: null.</summary>
		public readonly string File;

		/// <summary>Terraria: the MusicID (0 = Automatic). Smash: 0.</summary>
		public readonly int MusicId;

		/// <summary>The name the Melee menu shows (English, visible).</summary>
		public readonly string Title;
		public readonly string Group;

		public FightSong(string file, int musicId, string title, string group = null)
		{
			File = file;
			MusicId = musicId;
			Title = title;
			Group = group ?? (file != null ? SmashFightSongs.SourceOf(file) : "Terraria");
		}

		public static FightSong Smash(string file, string title) => new(file, 0, title);

		public static FightSong Terraria(int id, string title, string group = "Terraria") => new(null, id, title, group);

		public static readonly FightSong SmashRandom = new("", 0, "Random");

		public static readonly FightSong TerrariaAutomatic = new(null, 0, "Automatic");
	}

	/// <summary>
	/// The player's fight music (U16), kept in CssConfig and edited in the Melee menu's Custom Rules. The defaults are the
	/// behaviour before U16: Terraria's music, Terraria deciding the track.
	/// </summary>
	public sealed class FightMusicChoice
	{
		/// <summary>False (default): fights play Terraria's music. True: a Melee song from the user's disc.</summary>
		public bool Smash;

		/// <summary>The Melee song (.hps file name); "" = Random, one pick per fight.</summary>
		public string SmashSong = "";

		/// <summary>The Terraria song (MusicID); 0 = Automatic (biome, boss and event music as always).</summary>
		public int TerrariaSong;

		public FightMusicChoice Clone() => new() { Smash = Smash, SmashSong = SmashSong ?? "", TerrariaSong = TerrariaSong };

		public bool SameAs(FightMusicChoice o)
			=> o != null && Smash == o.Smash && string.Equals(SmashSong ?? "", o.SmashSong ?? "", StringComparison.OrdinalIgnoreCase)
			   && TerrariaSong == o.TerrariaSong;

		public override string ToString()
			=> $"{(Smash ? "Smash" : "Terraria")} (Smash song {(string.IsNullOrEmpty(SmashSong) ? "Random" : SmashSong)}, Terraria song {(TerrariaSong > 0 ? TerrariaSong.ToString() : "Automatic")})";
	}

	/// <summary>
	/// hotfix-bossrush (items 3 and 4): several Melee songs at once, the Boss Rush's music choice. <see cref="Random"/>: any Melee song
	/// of the disc (the Random pool); otherwise the chosen <see cref="Files"/> (one or several). br-music-font: a song plays until it
	/// ENDS (one pass to its loop point), whatever the bosses and rounds do; then a random one of the choice follows, never the same
	/// song twice in a row when more than one can play (<see cref="FightMusicRules.PickBossRushSong"/>); a single song just loops.
	/// At least one file always stays chosen, so turning Random off always leaves something to play. Default: Final Destination only.
	/// </summary>
	public sealed class SongPicks
	{
		public bool Random;
		public readonly List<string> Files = new() { SmashFightSongs.FinalDestination };

		public bool Contains(string file)
		{
			foreach (string f in Files)
				if (string.Equals(f, file, StringComparison.OrdinalIgnoreCase))
					return true;
			return false;
		}

		/// <summary>Turns a song on or off; false (nothing changes) for the last song chosen, or an empty name.</summary>
		public bool Toggle(string file)
		{
			if (string.IsNullOrEmpty(file))
				return false;
			for (int i = 0; i < Files.Count; i++)
				if (string.Equals(Files[i], file, StringComparison.OrdinalIgnoreCase))
				{
					if (Files.Count == 1)
						return false;
					Files.RemoveAt(i);
					return true;
				}
			Files.Add(file);
			return true;
		}

		/// <summary>The files as one saved string ("a.hps,b.hps").</summary>
		public string FilesField => string.Join(",", Files);

		/// <summary>A saved string back to files: unknown names are kept (shown as missing), repeats dropped; nothing left = the default.</summary>
		public void SetFiles(string field)
		{
			Files.Clear();
			if (!string.IsNullOrEmpty(field))
				foreach (string part in field.Split(','))
				{
					string f = part.Trim();
					if (f.Length > 0 && !Contains(f))
						Files.Add(f);
				}
			if (Files.Count == 0)
				Files.Add(SmashFightSongs.FinalDestination);
		}

		public SongPicks Clone()
		{
			var c = new SongPicks { Random = Random };
			c.Files.Clear();
			c.Files.AddRange(Files);
			return c;
		}

		public override string ToString() => Random ? "Random" : string.Join(" + ", Files.ConvertAll(SmashFightSongs.TitleOf));
	}

	/// <summary>
	/// Melee's battle songs, as the stages of the user's own disc ask for them. Each VS stage's grGroundParam row (gr/types.h
	/// StageParam: x4 the stage's song, x8 its alternate) names an id of lbaudio_ax.c's hps file table; the titles are the
	/// stages that play them (garden.hps is Kongo Jungle's song and kongo.hps Jungle Japes', as the stage files say), with
	/// the alternates' own names where they are well known. The 1P battle songs (Metal Battle, Giga Bowser, the Targets,
	/// Home-Run Contest, the Brinstar escape) close the list. Menus, fanfares, the opening and the ending are not fight
	/// music and are left out. File names and titles only: the audio is read from the user's files at run time, never
	/// shipped (tests/catalog/stage_bgm.py of the task's private folder reads the stage rows offline).
	/// </summary>
	public static class SmashFightSongs
	{
		public static string SourceOf(string file) => file?.ToLowerInvariant() switch
		{
			"castle.hps" or "rcruise.hps" or "inis1_01.hps" or "inis2_01.hps" or "inis1_02.hps" or "inis2_02.hps" or "docmari.hps" or "smari3.hps" => "Super Mario",
			"garden.hps" or "kongo.hps" or "old_dk.hps" => "Donkey Kong",
			"greatbay.hps" or "shrine.hps" or "saria.hps" => "The Legend of Zelda",
			"zebes.hps" or "kraid.hps" or "siren.hps" => "Metroid",
			"ystory.hps" or "yorster.hps" or "old_ys.hps" => "Yoshi",
			"izumi.hps" or "greens.hps" or "old_kb.hps" => "Kirby",
			"corneria.hps" or "venom.hps" => "Star Fox",
			"pstadium.hps" or "pura.hps" or "pokesta.hps" => "Pokemon",
			"mutecity.hps" or "bigblue.hps" => "F-Zero",
			"onetto.hps" or "fourside.hps" or "onetto2.hps" => "EarthBound",
			"icemt.hps" => "Ice Climber",
			"flatzone.hps" => "Game & Watch",
			"akaneia.hps" => "Fire Emblem",
			"mrider.hps" => "Mach Rider",
			"baloon.hps" => "Balloon Fight",
			"sp_zako.hps" or "sp_end.hps" or "hyaku.hps" or "hyaku2.hps" or "sp_metal.hps" or "sp_giga.hps" or "target.hps" or "1p_qk.hps" => "Super Smash Bros. Melee",
			_ => "Other",
		};

		public static readonly FightSong[] All =
		{
			FightSong.Smash("izumi.hps", "Fountain of Dreams"),
			FightSong.Smash("pstadium.hps", "Pokemon Stadium"),
			FightSong.Smash("castle.hps", "Princess Peach's Castle"),
			FightSong.Smash("garden.hps", "Kongo Jungle"),
			FightSong.Smash("zebes.hps", "Brinstar"),
			FightSong.Smash("corneria.hps", "Corneria"),
			FightSong.Smash("ystory.hps", "Yoshi's Story"),
			FightSong.Smash("onetto.hps", "Onett"),
			FightSong.Smash("mutecity.hps", "Mute City"),
			FightSong.Smash("rcruise.hps", "Rainbow Cruise"),
			FightSong.Smash("kongo.hps", "Jungle Japes"),
			FightSong.Smash("greatbay.hps", "Great Bay"),
			FightSong.Smash("shrine.hps", "Temple"),
			FightSong.Smash("kraid.hps", "Brinstar Depths"),
			FightSong.Smash("yorster.hps", "Yoshi's Island"),
			FightSong.Smash("greens.hps", "Green Greens"),
			FightSong.Smash("fourside.hps", "Fourside"),
			FightSong.Smash("inis1_01.hps", "Mushroom Kingdom"),
			FightSong.Smash("inis2_01.hps", "Mushroom Kingdom II"),
			FightSong.Smash("venom.hps", "Venom"),
			FightSong.Smash("pura.hps", "Poke Floats"),
			FightSong.Smash("bigblue.hps", "Big Blue"),
			FightSong.Smash("icemt.hps", "Icicle Mountain"),
			FightSong.Smash("flatzone.hps", "Flat Zone"),
			FightSong.Smash("old_kb.hps", "Dream Land 64"),
			FightSong.Smash("old_ys.hps", "Yoshi's Island 64"),
			FightSong.Smash("old_dk.hps", "Kongo Jungle 64"),
			FightSong.Smash("sp_zako.hps", "Battlefield"),
			FightSong.Smash("sp_end.hps", "Final Destination"),
			// the stages' alternate songs (StageParam x8)
			FightSong.Smash("pokesta.hps", "Pokemon Stadium (alternate)"),
			FightSong.Smash("mrider.hps", "Mach Rider"),
			FightSong.Smash("saria.hps", "Saria's Song"),
			FightSong.Smash("akaneia.hps", "Fire Emblem"),
			FightSong.Smash("docmari.hps", "Dr. Mario"),
			FightSong.Smash("baloon.hps", "Balloon Fight"),
			FightSong.Smash("onetto2.hps", "Onett (alternate)"),
			FightSong.Smash("smari3.hps", "Super Mario Bros. 3"),
			FightSong.Smash("hyaku.hps", "Multi-Man Melee 1"),
			FightSong.Smash("hyaku2.hps", "Multi-Man Melee 2"),
			// the Mushroom Kingdom stages' second pair (StageParam xC)
			FightSong.Smash("inis1_02.hps", "Mushroom Kingdom (variant)"),
			FightSong.Smash("inis2_02.hps", "Mushroom Kingdom II (variant)"),
			// 1P battles
			FightSong.Smash("sp_metal.hps", "Metal Battle"),
			FightSong.Smash("sp_giga.hps", "Giga Bowser"),
			FightSong.Smash("target.hps", "Break the Targets"),
			FightSong.Smash("1p_qk.hps", "Home-Run Contest"),
			FightSong.Smash("siren.hps", "Brinstar Escape"),
		};

		/// <summary>Random draws from the first entries only: the VS stages' songs and their alternates (not the Mushroom
		/// Kingdom variants or the 1P songs, short loops that are still in the list to pick by name).</summary>
		public const int RandomPool = 39;

		/// <summary>hotfix-bossrush (items 3 and 4): Final Destination's song, the default Smash song of fights and of Boss Rush.</summary>
		public const string FinalDestination = "sp_end.hps";

		/// <summary>The title of a file of the catalog, else the file name itself; "Random" for "".</summary>
		public static string TitleOf(string file)
		{
			if (string.IsNullOrEmpty(file))
				return FightSong.SmashRandom.Title;
			foreach (FightSong s in All)
				if (string.Equals(s.File, file, StringComparison.OrdinalIgnoreCase))
					return s.Title;
			return file;
		}
	}

	/// <summary>What the fight-music owner plays this frame.</summary>
	public enum FightMusicPlan
	{
		/// <summary>Nothing is overridden: Terraria decides its music as always (outside fights, and the default).</summary>
		TerrariaAsUsual,
		/// <summary>Terraria's music, with the track the player picked.</summary>
		TerrariaSong,
		/// <summary>The Melee song of this fight; Terraria's music stays silent.</summary>
		SmashSong,
	}

	/// <summary>The fight-music decisions, Terraria-free (the synthetic tests run them).</summary>
	public static class FightMusicRules
	{
		/// <summary>
		/// A fight, for the music (user decision G13/U16): a match of an original Melee mode (Melee: Stock or Time; Special
		/// Melee: Stamina) started from the Melee menu with a stage, its arena anchor placed. Terrasmash is not, with or
		/// without the key-G arena (its mode stays Terrasmash), and neither is the game menu.
		/// </summary>
		public static bool IsFight(bool gameMenu, bool anchorActive, bool matchPlanned, TerrasmashMode mode)
			=> !gameMenu && anchorActive && matchPlanned && TerrasmashModes.Arena(mode) == ArenaKind.MapAnchor;

		/// <param name="fight">A fight is on and no Melee screen owns the music (FightMusicSystem.FightOn and not OtherOwner).</param>
		/// <param name="terrariaBossMusic">Terraria's own decision this frame is boss music.</param>
		/// <param name="bossMusicFirst">Boss music beats the fight's song: always, by the user's decision (G13/U16), until the
		/// future boss rush mode lets the player choose (FightMusicSystem.SongBeatsBossMusic).</param>
		/// <param name="smashUnavailable">This fight's Melee song is missing or failed: the fallback is the Terraria side.</param>
		public static FightMusicPlan Plan(bool fight, FightMusicChoice c, bool terrariaBossMusic, bool bossMusicFirst, bool smashUnavailable)
		{
			if (!fight || c == null || bossMusicFirst && terrariaBossMusic)
				return FightMusicPlan.TerrariaAsUsual;
			if (c.Smash && !smashUnavailable)
				return FightMusicPlan.SmashSong;
			return c.TerrariaSong > 0 ? FightMusicPlan.TerrariaSong : FightMusicPlan.TerrariaAsUsual;
		}

		/// <summary>
		/// The Melee song of a fight: the chosen file when the disc has it (else null: missing), or one of the available files
		/// at random when the choice is Random (null when none is available). <paramref name="next"/>(n) returns 0..n-1.
		/// </summary>
		public static string Resolve(FightMusicChoice c, IReadOnlyList<string> available, Func<int, int> next)
		{
			if (c == null || available == null)
				return null;
			if (!string.IsNullOrEmpty(c.SmashSong))
			{
				foreach (string f in available)
					if (string.Equals(f, c.SmashSong, StringComparison.OrdinalIgnoreCase))
						return f;
				return null;
			}
			if (available.Count == 0)
				return null;
			int i = next?.Invoke(available.Count) ?? 0;
			return available[Math.Clamp(i, 0, available.Count - 1)];
		}

		/// <summary>
		/// hotfix-bossrush (items 3 and 4), br-music-font: the Boss Rush song that follows the one that just ended (the first of the run:
		/// <paramref name="last"/> null). Random: one of <paramref name="randomPool"/> (the Random pool's songs found on the disc);
		/// otherwise one of the chosen files the disc has (<paramref name="onDisc"/>), in the order chosen. With more than one candidate
		/// the song that just played (<paramref name="last"/>) is left out, so no song plays twice in a row. Null when nothing can play
		/// (no chosen song on the disc): Terraria's music then, as for a missing song. <paramref name="next"/>(n) returns 0..n-1.
		/// </summary>
		public static string PickBossRushSong(SongPicks picks, IReadOnlyList<string> randomPool, IReadOnlyList<string> onDisc, string last, Func<int, int> next)
		{
			List<string> candidates = BossRushCandidates(picks, randomPool, onDisc);
			if (candidates.Count > 1 && !string.IsNullOrEmpty(last))
				candidates.RemoveAll(c => string.Equals(c, last, StringComparison.OrdinalIgnoreCase));
			if (candidates.Count == 0)
				return null;
			int i = next?.Invoke(candidates.Count) ?? 0;
			return candidates[Math.Clamp(i, 0, candidates.Count - 1)];
		}

		/// <summary>
		/// The song resolved for <paramref name="resolvedFor"/> no longer matches the choice (<paramref name="smashSong"/>): the song of the
		/// old choice stops and the new one is resolved. br-music-font: the Boss Rush's choice is the same for the whole run
		/// (<see cref="BossRushSongRun.ChoiceKey"/>), so a new boss or round never makes a resolution stale.
		/// </summary>
		public static bool ResolutionStale(bool resolved, string resolvedFor, string smashSong)
			=> resolved && !string.Equals(smashSong, resolvedFor, StringComparison.OrdinalIgnoreCase);

		/// <summary>br-music-font: the songs the Boss Rush's choice can play now (Random pool's, or the chosen ones, that the disc has), without repeats.</summary>
		public static List<string> BossRushCandidates(SongPicks picks, IReadOnlyList<string> randomPool, IReadOnlyList<string> onDisc)
		{
			var candidates = new List<string>();
			if (picks == null)
				return candidates;
			if (picks.Random)
			{
				if (randomPool != null)
					foreach (string f in randomPool)
						if (!string.IsNullOrEmpty(f) && !candidates.Exists(c => string.Equals(c, f, StringComparison.OrdinalIgnoreCase)))
							candidates.Add(f);
			}
			else if (onDisc != null)
			{
				foreach (string f in picks.Files)
					foreach (string d in onDisc)
						if (string.Equals(f, d, StringComparison.OrdinalIgnoreCase))
						{
							if (!candidates.Exists(c => string.Equals(c, d, StringComparison.OrdinalIgnoreCase)))
								candidates.Add(d);
							break;
						}
			}
			return candidates;
		}

		/// <summary>"OverworldDay" -> "Overworld Day", "Boss1" -> "Boss 1", "OtherworldlyUGCorrption" -> "Otherworldly Underground Corruption".</summary>
		public static string PrettyMusicName(string field)
		{
			if (string.IsNullOrEmpty(field))
				return field;
			string s = field.Replace("Corrption", "Corruption").Replace("WoF", "Wall of Flesh").Replace("UG", "Underground ");
			var b = new System.Text.StringBuilder(s.Length + 8);
			for (int i = 0; i < s.Length; i++)
			{
				char ch = s[i];
				char prev = i > 0 ? s[i - 1] : ' ';
				if (i > 0 && prev != ' ' && ch != ' ' && (char.IsUpper(ch) && !char.IsUpper(prev) || char.IsDigit(ch) && !char.IsDigit(prev)))
					b.Append(' ');
				b.Append(ch);
			}
			return b.ToString().Replace("  ", " ").Replace(" Of ", " of ").Replace("Old Ones", "Old One's").Trim();
		}
	}

	/// <summary>
	/// br-music-font: the song of a Boss Rush run (Terraria-free; FightMusicSystem drives it, the synthetic tests too). One song plays
	/// for the whole run and is never restarted because a boss, a round or a respawn begins: its choice key (<see cref="ChoiceKey"/>)
	/// is the run, not the boss, so the fight-music owner sees no change of choice. The song changes only when it ENDS (one full pass
	/// to its loop point): <see cref="Pick"/> then gives the next one, never the one that just played while another can play.
	/// <see cref="EndsAtLoop"/> says whether the stream must stop at the loop point to let a different song follow (more than one
	/// candidate) or may keep looping (a single song: it loops, as Melee's stage songs do).
	/// </summary>
	public sealed class BossRushSongRun
	{
		/// <summary>The choice of the run for the fight-music owner ("|" is never in a file name): the same for every boss of the run.</summary>
		public const string ChoiceKey = "|boss rush";

		private string _last;

		/// <summary>The file playing (or about to), null when none can play.</summary>
		public string Playing { get; private set; }

		/// <summary>More than one song can follow this one: the stream stops at its loop point instead of looping.</summary>
		public bool EndsAtLoop { get; private set; }

		/// <summary>The Boss Rush's choice for the fight-music owner: Smash or Terraria by the run's music rule, and the run's own key.</summary>
		public static void Choose(FightMusicChoice into, bool smashWins)
		{
			into.Smash = smashWins;
			into.SmashSong = ChoiceKey;
		}

		/// <summary>The first song of the run, or the one after the song that ended.</summary>
		public string Pick(SongPicks picks, IReadOnlyList<string> randomPool, IReadOnlyList<string> onDisc, Func<int, int> next)
		{
			Playing = FightMusicRules.PickBossRushSong(picks, randomPool, onDisc, _last, next);
			EndsAtLoop = FightMusicRules.BossRushCandidates(picks, randomPool, onDisc).Count > 1;
			if (Playing != null)
				_last = Playing;
			return Playing;
		}

		/// <summary>The run is over (or another one begins): nothing is remembered, the next run's first song is free.</summary>
		public void Forget()
		{
			_last = null;
			Playing = null;
			EndsAtLoop = false;
		}
	}

	/// <summary>
	/// The one owner of the fight song's transitions (Terraria-free; FightMusicSystem feeds it once a frame and does what it
	/// answers). Never two songs at once: Terraria is silenced (Main.newMusic = 0) from the moment a Melee song is wanted,
	/// the song starts only once Terraria's music is quiet (or after <see cref="MaxWaitFrames"/>), and when the song is no
	/// longer wanted it fades out over <see cref="FadeFrames"/> while Terraria stays silent; Terraria gets its music back
	/// only when the song is gone. A hard stop (a Melee screen takes the music, the world closes) ends it at once.
	/// </summary>
	public sealed class FightMusicMixer
	{
		public const float TerrariaQuiet = 0.05f;
		public const int MaxWaitFrames = 180;
		public const int FadeFrames = 30;

		public enum Phase { Off, WaitForTerraria, Playing, FadingOut }

		[Flags]
		public enum Act { None = 0, Start = 1, FadeOut = 2, StopNow = 4 }

		public struct Frame
		{
			/// <summary>The plan is <see cref="FightMusicPlan.SmashSong"/>.</summary>
			public bool WantSong;
			/// <summary>Another owner takes the music now (a Melee screen, the match end's freeze, the world closing).</summary>
			public bool HardStop;
			/// <summary>The loudest Terraria track (musicFade x music volume), 0..1.</summary>
			public float TerrariaLevel;
			/// <summary>The song object is gone (faded out, failed, never opened).</summary>
			public bool SongGone;
		}

		public Phase State { get; private set; }

		public int Waited { get; private set; }

		/// <summary>Terraria's music must be silent this frame (Main.newMusic = 0).</summary>
		public bool SilenceTerraria => State != Phase.Off;

		public Act Step(in Frame f)
		{
			if (f.HardStop)
			{
				bool had = State != Phase.Off;
				State = Phase.Off;
				Waited = 0;
				return had ? Act.StopNow : Act.None;
			}
			switch (State)
			{
				case Phase.Off:
					if (!f.WantSong)
						return Act.None;
					State = Phase.WaitForTerraria;
					Waited = 0;
					return Wait(f);
				case Phase.WaitForTerraria:
					if (!f.WantSong)
					{
						State = Phase.Off;
						return Act.None;
					}
					return Wait(f);
				case Phase.Playing:
					if (f.SongGone)
					{
						State = Phase.Off;   // failed or closed: the owner falls back (FightMusicRules.Plan's smashUnavailable)
						return Act.None;
					}
					if (!f.WantSong)
					{
						State = Phase.FadingOut;
						return Act.FadeOut;
					}
					return Act.None;
				default:
					if (f.SongGone)
						State = Phase.Off;
					return Act.None;
			}
		}

		private Act Wait(in Frame f)
		{
			Waited++;
			if (f.TerrariaLevel > TerrariaQuiet && Waited < MaxWaitFrames)
				return Act.None;
			State = Phase.Playing;
			return Act.Start;
		}

		/// <summary>The song could not start (missing, damaged): back to Off, Terraria's music returns.</summary>
		public void Abort()
		{
			State = Phase.Off;
			Waited = 0;
		}
	}

	/// <summary>
	/// The music rows of the Melee menu's Custom Rules (U16, user decision G13: inside Custom Rules, as Melee keeps its options
	/// there): fight music Smash / Terraria, the Smash song, the Terraria song, and the two song lists, each catalog on its
	/// own. Terraria-free; ModeMenuSession drives it (Custom Rules' rows 4..6 are this class's rows 0..2).
	/// </summary>
	public sealed class FightMusicMenu
	{
		public const int Rows = 3;

		/// <summary>Song-list rows on screen at once: Melee's four bars, the description line stays where it is (the Boss Rush page shows more).</summary>
		public int VisibleRows = ModeMenuSession.MaxVisibleRows;

		/// <summary>
		/// hotfix-bossrush (item 4): the Boss Rush songs page uses this same picker (the series / source groups, the disc's songs) with
		/// several songs at once: A on Random turns it on or off, A on a song turns that song on or off and the list stays open (at
		/// least one song stays on). Null (Custom Rules): one song, A chooses it and goes back.
		/// </summary>
		public SongPicks Multi;

		public enum Row { Source = 0, SmashSong = 1, TerrariaSong = 2 }

		public readonly FightMusicChoice Choice;

		/// <summary>Random first, then the Melee songs found on the user's disc.</summary>
		public readonly IReadOnlyList<FightSong> Smash;

		/// <summary>Automatic first, then Terraria's tracks.</summary>
		public readonly IReadOnlyList<FightSong> Terraria;

		/// <summary>The list on screen is the Smash one (else Terraria's).</summary>
		public bool ListIsSmash { get; private set; }

		/// <summary>The first list entry on screen.</summary>
		public int ListTop { get; private set; }

		public FightMusicMenu(FightMusicChoice choice, IReadOnlyList<FightSong> smash, IReadOnlyList<FightSong> terraria)
		{
			Choice = choice ?? new FightMusicChoice();
			Smash = smash != null && smash.Count > 0 ? smash : new[] { FightSong.SmashRandom };
			Terraria = terraria != null && terraria.Count > 0 ? terraria : new[] { FightSong.TerrariaAutomatic };
		}

		private IReadOnlyList<FightSong> _list;
		private string _group;
		public bool InGroup => _group != null;
		public IReadOnlyList<FightSong> List => _list ?? (ListIsSmash ? Smash : Terraria);

		private void ShowGroups()
		{
			_group = null;
			var rows = new List<FightSong>();
			var seen = new HashSet<string>();
			foreach (FightSong song in ListIsSmash ? Smash : Terraria)
			{
				if (song.File == "" || song.File == null && song.MusicId == 0)
					rows.Add(song);
				else if (seen.Add(song.Group))
					rows.Add(new FightSong(null, -1, song.Group, song.Group));
			}
			_list = rows;
			ListTop = 0;
		}

		public bool BackToGroups(out int cursor)
		{
			cursor = 0;
			if (!InGroup) return false;
			string previous = _group;
			ShowGroups();
			for (int i = 0; i < List.Count; i++)
				if (List[i].MusicId == -1 && List[i].Group == previous) cursor = i;
			Scroll(cursor);
			return true;
		}

		/// <summary>The entry of the current choice in a catalog, or -1 (a saved song the disc no longer has).</summary>
		public int IndexOfChoice(bool smash)
		{
			IReadOnlyList<FightSong> l = smash ? Smash : Terraria;
			for (int i = 0; i < l.Count; i++)
				if (smash ? string.Equals(l[i].File, Choice.SmashSong ?? "", StringComparison.OrdinalIgnoreCase) : l[i].MusicId == Choice.TerrariaSong)
					return i;
			return -1;
		}

		/// <summary>The chosen song's title; a Smash song that is not on the disc says so.</summary>
		public string ChoiceTitle(bool smash)
		{
			int i = IndexOfChoice(smash);
			if (i >= 0)
				return (smash ? Smash : Terraria)[i].Title;
			return smash ? SmashFightSongs.TitleOf(Choice.SmashSong) + " (missing)" : "Track " + Choice.TerrariaSong;
		}

		public string Label(bool list, int row)
		{
			if (list)
			{
				if (row < 0 || row >= List.Count)
					return "";
				FightSong song = List[row];
				if (Multi != null)
					return MultiLabel(song);
				bool chosen = song.MusicId != -1 && (ListIsSmash ? string.Equals(song.File, Choice.SmashSong ?? "", StringComparison.OrdinalIgnoreCase) : song.MusicId == Choice.TerrariaSong);
				return (chosen ? "* " : "") + List[row].Title;
			}
			return (Row)row switch
			{
				Row.Source => "Fight Music: " + (Choice.Smash ? "Smash" : "Terraria"),
				Row.SmashSong => "Smash Song: " + ChoiceTitle(true),
				Row.TerrariaSong => "Terraria Song: " + ChoiceTitle(false),
				_ => "",
			};
		}

		/// <summary>hotfix-bossrush (item 4): a row of the several-songs picker: "* " on Random and on every chosen song; a series with the number of its songs that are on.</summary>
		private string MultiLabel(FightSong song)
		{
			if (song.File == "")
				return (Multi.Random ? "* " : "") + song.Title + ": " + (Multi.Random ? "On" : "Off");
			if (song.MusicId == -1)
			{
				int on = 0;
				foreach (FightSong s in Smash)
					if (s.Group == song.Group && !string.IsNullOrEmpty(s.File) && Multi.Contains(s.File))
						on++;
				return on > 0 ? $"{song.Title} ({on})" : song.Title;
			}
			return (Multi.Contains(song.File) ? "* " : "") + song.Title;
		}

		/// <summary>The line under the list. Its button letters are the physical ones of <paramref name="buttons"/>.</summary>
		public string Description(bool list, int cursor, in ButtonMap buttons)
		{
			string select = MenuButtonHints.AcceptWord(buttons), back = MenuButtonHints.BackWord(buttons); // g58c-songs, menu-ab: the device's words
			if (list && Multi != null)
			{
				FightSong row = cursor >= 0 && cursor < List.Count ? List[cursor] : default;
				if (InGroup)
					return Multi.Random ? _group + ". " + select + ": song on / off (kept for when Random is off). " + back + ": sources."
						: _group + ". " + select + ": song on / off; when one ends, another follows. " + back + ": sources.";
				return row.File == "" ? "Random: any Melee song of your disc; when one ends, another follows. " + select + ": on / off."
					: select + ": open this series and turn its songs on or off.";
			}
			if (list)
				return InGroup ? _group + ". " + select + ": choose song. " + back + ": sources." : "Choose a game or series to browse its songs.";
			return (Row)cursor switch
			{
				Row.Source => Choice.Smash ? "Melee and Special Melee matches play the Smash song below." : "Melee and Special Melee matches play Terraria's music.",
				Row.SmashSong => "The Smash song of your matches, from your own disc. Random: a stage song each match.",
				Row.TerrariaSong => "The Terraria song of your matches. Automatic: Terraria decides as usual.",
				_ => "",
			};
		}

		/// <summary>The title of the song list on screen.</summary>
		public string Title(bool list) => _group ?? (ListIsSmash ? "Smash: Series / Source" : "Terraria: Games");

		/// <summary>Left / right on a music row of Custom Rules: the source flips; a song steps through its catalog.</summary>
		public void Adjust(int row, int delta)
		{
			switch ((Row)row)
			{
				case Row.Source:
					Choice.Smash = !Choice.Smash;
					return;
				case Row.SmashSong:
				case Row.TerrariaSong:
					bool smash = (Row)row == Row.SmashSong;
					IReadOnlyList<FightSong> l = smash ? Smash : Terraria;
					int i = IndexOfChoice(smash);
					int next = i < 0 ? (delta > 0 ? 0 : l.Count - 1) : ((i + delta) % l.Count + l.Count) % l.Count;
					Set(l[next]);
					return;
			}
		}

		/// <summary>Opens a catalog at its game/series list; Random or Automatic is first.</summary>
		public int OpenList(bool smash)
		{
			ListIsSmash = smash;
			ShowGroups();
			int i = 0;
			Scroll(i);
			return i;
		}

		/// <summary>Keeps <paramref name="cursor"/> on screen.</summary>
		public void Scroll(int cursor)
		{
			int n = List.Count;
			if (cursor < ListTop)
				ListTop = cursor;
			else if (cursor >= ListTop + VisibleRows)
				ListTop = cursor - VisibleRows + 1;
			ListTop = Math.Clamp(ListTop, 0, Math.Max(0, n - VisibleRows));
		}

		/// <summary>hotfix-bossrush (item 4): the last Pick of the several-songs picker was refused (the last song chosen): the caller plays the error sound.</summary>
		public bool Refused { get; private set; }

		/// <summary>A opens a source (false), or chooses a song and returns to Custom Rules (true). Several songs (<see cref="Multi"/>): A turns Random or a song on or off and stays (false).</summary>
		public bool Pick(int entry)
		{
			Refused = false;
			if (entry < 0 || entry >= List.Count) return false;
			FightSong song = List[entry];
			if (Multi != null && song.MusicId != -1)
			{
				if (song.File == "")
					Multi.Random = !Multi.Random;
				else if (!string.IsNullOrEmpty(song.File))
					Refused = !Multi.Toggle(song.File);
				return false;
			}
			if (song.MusicId == -1)
			{
				_group = song.Group;
				var rows = new List<FightSong>();
				foreach (FightSong s in ListIsSmash ? Smash : Terraria)
					if (s.Group == _group && !(s.File == "" || s.File == null && s.MusicId == 0)) rows.Add(s);
				_list = rows;
				ListTop = 0;
				return false;
			}
			Set(song);
			return true;
		}

		private void Set(FightSong s)
		{
			if (s.File != null)
				Choice.SmashSong = s.File;
			else
				Choice.TerrariaSong = s.MusicId;
		}
	}
}
