// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The game modes the character select screen offers (docs/TERRASMASH_MODES.md). The first is this mod's own;
	/// the others are Melee's VS rules as the decomp names them (gm/forward.h: MatchKind_Time, MatchKind_Stock and the
	/// GmVsMode_Stamina special mode). Coin and Bonus are not offered: melee_core.dll's mtb_set_match accepts
	/// match_kind 1 (stock) only, and neither has a Terraria meaning yet.
	/// </summary>
	public enum TerrasmashMode
	{
		/// <summary>
		/// Terrasmash (the default). One player per PC: P1 picks a fighter, P2-P4 stay closed. HP (Melee's stamina
		/// numbers: 150 HP, the engine's KO at 0), no time limit, no stocks, no match end. A KO brings the fighter back
		/// at once on the engine's own respawn platform at a safe spot near the world spawn, with full HP: never
		/// Terraria's death nor its respawn timer. The countdown plays once, when the match starts.
		/// </summary>
		Terrasmash = 0,
		/// <summary>Melee's stock match (MatchKind_Stock): N stocks, KO by the blast zones around the arena anchor.</summary>
		Stock = 1,
		/// <summary>Melee's time match (MatchKind_Time): a clock, KOs count, the anchor's blast zones. The engine plays stock
		/// rules (its mtb_set_match takes match_kind 1 only) and the host counts the clock.</summary>
		Time = 2,
		/// <summary>Melee's Special Melee > Stamina (GmVsMode_Stamina): 150 HP, one life, the anchor's blast zones, the
		/// match ends when one fighter is left.</summary>
		Stamina = 3,
		/// <summary>
		/// R17 (task g16): Special Melee > Boss Rush. The stamina rules on the anchor (HP, Final Destination's blast zones),
		/// against Terraria's own bosses one after another (Common/BossRush: the roster, the EncounterDirector and its Terraria
		/// adapter). The run ends when every chosen boss is really dead (won) or when no player is standing and nobody has a
		/// life left (lost). Each player has Custom Rules' stocks as lives and comes back 3 s after a KO (R07).
		/// </summary>
		BossRush = 4,
	}

	/// <summary>Where the arena of a mode comes from.</summary>
	public enum ArenaKind
	{
		/// <summary>No anchor: the whole Terraria world, Terraria's camera (Terrasmash).</summary>
		World,
		/// <summary>An arena anchor the player picks on the map (the original Smash modes): Final Destination's blast
		/// zones, camera bounds and respawn points around it, optionally Final Destination itself built there.</summary>
		MapAnchor,
	}

	/// <summary>
	/// What each mode means, as pure data for the screen, the stage select and the match (Terraria-free). The screen
	/// cycles them in this order with A on the mode name, the way Melee cycles its VS rules there.
	/// </summary>
	public static class TerrasmashModes
	{
		public const TerrasmashMode Default = TerrasmashMode.Terrasmash;
		public const int Count = 5;

		/// <summary>Melee's stamina HP (the only value its menu offers); ModesConfig.StaminaHp may extend it.</summary>
		public const int StaminaHpDefault = 150;

		/// <summary>
		/// The stamina HP a match is created with (R2 of review R1, finding 2): a Boss Rush always plays Melee's 150, whatever
		/// ModesConfig.StaminaHp says (its screen offers no HP: TASK_BOSSRUSH_V2 item 8); every other mode keeps the setting,
		/// clamped as MeleeModes always did. This is the value MeleeModes.BeforeCreateFighters sends to mtb_set_match.
		/// </summary>
		public static int StaminaHpFor(TerrasmashMode mode, int configuredHp)
			=> mode == TerrasmashMode.BossRush ? StaminaHpDefault : Math.Clamp(configuredHp, 1, 999);

		/// <summary>Melee's default time limit (gmMainLib_DefaultGameRules: time_limit 2 minutes): Custom Rules' starting value.</summary>
		public const int DefaultTimeLimitSeconds = 120;

		public static TerrasmashMode Next(TerrasmashMode m) => (TerrasmashMode)(((int)m + 1) % Count);

		public static TerrasmashMode Previous(TerrasmashMode m) => (TerrasmashMode)(((int)m + Count - 1) % Count);

		/// <summary>The name the screen shows on the mode name and in its chat (English, visible).</summary>
		public static string Name(TerrasmashMode m) => m switch
		{
			TerrasmashMode.Terrasmash => "Terrasmash",   // N05 R3: the mode's own name, written as the user wants
			TerrasmashMode.Stock => "STOCK",
			TerrasmashMode.Time => "TIME",
			TerrasmashMode.Stamina => "STAMINA",
			TerrasmashMode.BossRush => "BOSS RUSH",
			_ => "?",
		};

		/// <summary>True for the boss rush (g16): the stamina rules on the anchor plus the encounter director.</summary>
		public static bool IsBossRush(TerrasmashMode m) => m == TerrasmashMode.BossRush;

		/// <summary>
		/// True for the modes that let P2-P4 open (humans, and CPUs where <see cref="AllowsCpuSelect(TerrasmashMode)"/>): every mode since
		/// agent:fable-p2 (local multiplayer). Terrasmash used to be one player per PC; now its P2-P4 humans are local players
		/// on their own controllers, created next to the local fighter (Common/Engine/CpuDummies.WorldPlan). The online hook
		/// <see cref="IsOnePlayerPerPc"/> stays false for every mode.
		/// </summary>
		public static bool AllowsMultiplayer(TerrasmashMode m) => true;

		/// <summary>
		/// The character select may set a port to CPU. Terrasmash never does (Human and Closed only; a CPU carried from
		/// another mode is closed). Stock, Time and Stamina keep Melee's CPU. Boss Rush still shows a CPU on the select and
		/// drops it from the plan (<see cref="TerrasmashMatchPlan.ExcludeBossRushCpus"/>).
		/// </summary>
		public static bool AllowsCpuSelect(TerrasmashMode m) => m != TerrasmashMode.Terrasmash;

		/// <summary>
		/// cpu-focus phase A: the same question with the Experimental option "CPUs vs enemies" captured on (and the CPU export present: the
		/// caller passes both as one flag). Terrasmash then offers CPU too; every other mode answers as <see cref="AllowsCpuSelect(TerrasmashMode)"/>.
		/// </summary>
		public static bool AllowsCpuSelect(TerrasmashMode m, bool terrasmashCpus) => AllowsCpuSelect(m) || (terrasmashCpus && m == TerrasmashMode.Terrasmash); // cpu-focus-select

		public static ArenaKind Arena(TerrasmashMode m) => m == TerrasmashMode.Terrasmash ? ArenaKind.World : ArenaKind.MapAnchor;

		/// <summary>
		/// User rule (2026-10-22): the cheats (Infinite Air Jumps, Immune To Everything) and the fast anchor (the Fast anchor key,
		/// holding Select, the pause menu's Fast anchor, the Fast anchor value of Main menu button behavior) work only in Terrasmash.
		/// Melee's original modes (and Boss Rush) leave them off: their anchor is the match's own, set and ended by their screens.
		/// </summary>
		public static bool TerrasmashOnlyAllowed(TerrasmashMode m) => m == TerrasmashMode.Terrasmash;

		/// <summary>The short reason shown where a Terrasmash-only entry is greyed out (null when the mode allows it).</summary>
		public static string TerrasmashOnlyRefusal(TerrasmashMode m) => TerrasmashOnlyAllowed(m) ? null : "only in Terrasmash mode";

		/// <summary>True when the mode is played with stocks (the engine's stock rules).</summary>
		public static bool UsesStocks(TerrasmashMode m) => m == TerrasmashMode.Stock || m == TerrasmashMode.Time;

		/// <summary>True when the host counts a clock down (the engine's clock is not run by the DLL yet).</summary>
		public static bool UsesTimer(TerrasmashMode m) => m == TerrasmashMode.Time;

		/// <summary>True when the numbers are HP (Melee's stamina rules in the engine).</summary>
		public static bool UsesHp(TerrasmashMode m) => m == TerrasmashMode.Terrasmash || m == TerrasmashMode.Stamina || m == TerrasmashMode.BossRush;

		/// <summary>True when a KO is answered by this mod's instant respawn (never a match end, never Terraria's death).</summary>
		public static bool InstantRespawn(TerrasmashMode m) => m == TerrasmashMode.Terrasmash;

		/// <summary>
		/// g32: the native follow recentre runs only for host-view mode 1. Publish mode 1 (the Visible rectangle and the
		/// body boxes) when the arena anchor is up or Terrasmash's camera-limit rule is active. Mode 2 leaves the old rebase.
		/// FollowNoOffscreen still sets ignore_offscreen, so mode 1 does not arm off-screen damage.
		/// </summary>
		public static uint HostPictureMode(bool anchorActive, bool cameraLimitActive)
			=> anchorActive || cameraLimitActive ? 1u : 2u;

		/// <summary>
		/// g52: Terrasmash with the shared Melee camera keeps a 16:9 picture on every window. Player count, the camera-limit KO
		/// option and whether the local fighter exists this step are not arguments. The arena anchor and every other mode keep
		/// their own picture. <paramref name="sharedCamera"/> is that camera being the session's (armed or still held), not
		/// "this draw's frame happened to be active".
		/// </summary>
		public static bool SharedWidescreen(TerrasmashMode mode, bool anchorActive, bool sharedCamera)
			=> mode == TerrasmashMode.Terrasmash && !anchorActive && sharedCamera;

		/// <summary>
		/// g52: the next shared-camera hold. Melee off, the anchor, or any mode but Terrasmash clears it. A follow that is
		/// wanted or already on sets it. A false follow on the next creation leaves a hold that was already set (the frame
		/// after entry, a KO, a respawn). <paramref name="humans"/> is not read: 0, 1, 2 and 4 human players are the same picture.
		/// The camera-limit KO's own count stays in CameraLimitSystem.
		/// </summary>
		public static bool UpdateSharedHold(bool held, bool melee, TerrasmashMode mode, bool anchorActive, bool followWanted, bool followOn, int humans = 0)
		{
			_ = humans;
			bool terrasmash = !anchorActive && mode == TerrasmashMode.Terrasmash;
			if (!melee || !terrasmash)
				return false;
			if (followWanted || followOn)
				return true;
			return held;
		}

		/// <summary>
		/// g52: the shared 16:9 frame publishes host-view mode 1 (the Visible rectangle and the body boxes), the same picture the
		/// camera-limit KO already publishes. Mode 2 remains only when neither the anchor, the camera-limit rule nor the shared
		/// frame wants a picture.
		/// </summary>
		public static uint SharedPictureMode(bool anchorActive, bool cameraLimitActive, bool sharedWidescreen)
			=> HostPictureMode(anchorActive, cameraLimitActive) == 1u || sharedWidescreen ? 1u : 2u;

		/// <summary>
		/// g32: a pending respawn may hold the last survivor, but not past the respawn delay (LocalRespawn.RespawnDelaySteps,
		/// 180) plus <paramref name="maxHoldFrames"/>. 0 when the rules have no hold cap (the tests' control).
		/// </summary>
		public static int PendingHoldFrames(int maxHoldFrames)
			=> maxHoldFrames <= 0 ? 0 : 180 + maxHoldFrames;

		/// <summary>
		/// g32: Terrasmash with no arena owes every human the local respawn (the 3 s clock, the visible placement, the
		/// camera-limit pending hold) under every rule set it plays. Stamina is the default; Percent KO is the optional
		/// variant. Stock, TIME, menu Stamina and Boss Rush are other modes.
		/// </summary>
		public static bool OwesLocalRespawn(TerrasmashMode mode, bool anchorActive, bool staminaRules, bool percentRules)
			=> mode == TerrasmashMode.Terrasmash && !anchorActive && (staminaRules || percentRules);

		/// <summary>True when a finished match shows Melee's end (GAME!, the victory poses, the results): the original modes.</summary>
		public static bool HasMatchEnd(TerrasmashMode m) => m != TerrasmashMode.Terrasmash;

		/// <summary>
		/// boss-hits-debuffs-team (user 2026-10-15: "Boss rush no deja dar listo en equipo"): true when a team can win this mode's match, so team
		/// battle needs two teams to start (CssSession.Ready) and one team left ends it (CpuDummies' referee). Every mode but the BOSS RUSH,
		/// where team battle is every fighter on one side against the bosses (its director ends the run).
		/// </summary>
		public static bool TeamsCanWin(TerrasmashMode m) => m != TerrasmashMode.BossRush;

		/// <summary>
		/// The voice the screen plays when a mode stop is reached (docs/CSS_MATCH_START.md 1.6: mncharsel.c plays one of
		/// time 0x7535 / stock 0x7538 / coin 0x7537 / bonus 0x7536 by the saved rules, and the VS_STAMINA row's enter_sfx
		/// is 0x753B). Terrasmash plays HP numbers, so it takes the stamina voice; -1 would mean none.
		/// </summary>
		public static int VoiceOf(TerrasmashMode m) => m switch
		{
			TerrasmashMode.Terrasmash => 0x753B,
			TerrasmashMode.Stock => 0x7538,
			TerrasmashMode.Time => 0x7535,
			TerrasmashMode.Stamina => 0x753B,
			TerrasmashMode.BossRush => 0x753B,   // HP numbers too: the stamina voice
			_ => -1,
		};

		/// <summary>
		/// The marquee of the select screen's top bar (English, visible): Melee's own one-line phrases, composed as
		/// mncharsel.c composes them from SdSlChr's strings 0x4B-0x55 ("-minute" / "-life" + " KO fest!" / " survival
		/// test!", "An endless" with no time limit, "Fight to your last breath!" for stamina); TERRASMASH gets one in the
		/// same voice. Nothing else is written there (agent:melee-ui, D-user purist flow).
		/// </summary>
		public static string RulesLine(TerrasmashMode m, int stocks, int timeLimitSeconds, int staminaHp)
		{
			switch (m)
			{
				case TerrasmashMode.Terrasmash:
					return "An endless Terraria brawl!";
				case TerrasmashMode.Stock:
					// mncharsel.c: the digits, then "-life" (one stock) or "-man" (more), then " survival test!".
					return stocks < 2 ? "1-life survival test!" : $"{Math.Min(99, stocks)}-man survival test!";
				case TerrasmashMode.Time:
					return timeLimitSeconds > 0 ? $"{Math.Max(1, (timeLimitSeconds + 59) / 60)}-minute KO fest!" : "An endless KO fest!";
				case TerrasmashMode.Stamina:
					return "Fight to your last breath!";
				case TerrasmashMode.BossRush:
					// g16: one line in the same voice; the stocks are the lives of the run.
					return stocks < 2 ? "1-life boss rush!" : $"{Math.Min(99, stocks)}-life boss rush!";
				default:
					return "";
			}
		}

		/// <summary>What the screen says when a player tries to open P2-P4 in TERRASMASH (English, visible, short).</summary>
		public const string OnePlayerNotice = "Terrasmash: one player per PC";

		/// <summary>
		/// The seconds a TIME match's clock runs, from the option: 0 = no clock and no time-out, as Melee's "None"
		/// (gm_80167BC8: timer_enabled only when time_limit != 0; the marquee says "An endless KO fest!").
		/// </summary>
		public static int TimeLimitFor(int optionSeconds) => Math.Max(0, optionSeconds);

		/// <summary>
		/// ONLINE (docs/ONLINE_ROLLBACK.md, architecture A, parked): Terrasmash is the one-player-per-PC mode, so a
		/// future net session fills slots 1..3 from the peers' pads (mtb_set_slot by the net channel), never from this
		/// screen. This is the only hook the screen keeps for it: a mode that says "one player per PC" is net-shaped.
		/// Nothing is implemented.
		/// </summary>
		public static bool IsOnePlayerPerPc(TerrasmashMode m) => !AllowsMultiplayer(m);

		/// <summary>Mode by its stored number (saved with the player / in logs); out of range gives the default.</summary>
		public static TerrasmashMode FromInt(int v) => v >= 0 && v < Count ? (TerrasmashMode)v : Default;
	}
}
