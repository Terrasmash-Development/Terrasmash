// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The decisions of the hit bridge that need no Terraria type (docs/HIT_BRIDGE.md, "Intento 2"). HitBridge.cs and
	/// HitBridgePlayer.cs only collect Terraria's facts (an NPC, a projectile, a buff list) and ask this class; the synthetic
	/// bench compiles THIS file as it ships and runs it against the real melee_core.dll. THIS FILE MUST STAY TERRARIA-FREE.
	/// </summary>
	public static class HitBridgeLogic
	{
		/// <summary>MtbIncomingHit.SourceKind: 1 = an NPC's contact, 2 = a projectile, 3 = the environment (spikes, lava).</summary>
		public const int KindNpc = 1, KindProjectile = 2, KindEnvironment = 3;
		// Host identity only. Native packets retain the supported projectile format.
		public const int KindTerrarian = 4;

		/// <summary>
		/// native-v249 (row 18: "una ventana de 2 segundos de invulnerabilidad con el escudo antes de que se siga gastando, pero que se
		/// registre máximo un ataque aunque sean muchísimos de enemigos de Terraria"): with the victim's shield up (R19), an enemy's
		/// contact or a projectile (dart traps' too) is offered as a SHIELD-ONLY hit (MTB v2.49 MTB_HIF_SHIELD_ONLY): the engine
		/// records it on the Guard shield, Melee's shield damage and shieldstun, once; then <see cref="HitTickBrain.ShieldWindowFrames"/>
		/// of invulnerability in which no Terraria hit is offered. Tiles (spikes) and lava stay blocked without a cost (R19 as before;
		/// Melee's own hazards ignore shields).
		/// </summary>
		public static bool ShieldTakesHit(int kind) => kind == KindNpc || kind == KindProjectile || kind == KindTerrarian;

		/// <summary>Terraria's flamethrower AI (aiStyle 23): the Twins' EyeFire (101) and the trap's FlamesTrap (188), streams of short-lived flames.</summary>
		public const int FlamethrowerAiStyle = 23;

		/// <summary>
		/// ProjectileID.Count in this tree's tModLoader (vanilla types are below it; a mod type is not). HitBridgeDummies.ModLineHit asks
		/// ProjectileID.Count at runtime. Keep the two equal: a vanilla id must stay a ball here even when a caller passes lineHit.
		/// </summary>
		public const int VanillaProjectileCount = 1022;

		/// <summary>
		/// Hostile vanilla projectiles whose colliding test is a line that can reach a fighter the body rectangle does not contain:
		/// PhantasmalDeathray (455), StardustSoldierLaser (537), DD2BetsyFlameBreath (687), FairyQueenSunDance (923).
		/// Not in this list, on purpose: DD2BetsyFireball (686) and the cultist's ice ring (464), which also connect outside the body
		/// rectangle (old positions, or six boxes spun up to 720 px out) and are balls.
		/// </summary>
		public static bool IsVanillaBeam(int type)
			=> type == 455 || type == 537 || type == 687 || type == 923;

		/// <summary>
		/// boss-hits-debuffs-team (user 2026-10-15: the Twins' fire and several Calamity bosses dealt no damage): a hostile projectile that
		/// is a STREAM or a CONTINUOUS BEAM. It does not die on a hit (penetrate -1) and it is one of:
		/// the flamethrower AI (<see cref="FlamethrowerAiStyle"/>), even when the flame's own box contains the fighter;
		/// CursedFlameHostile (96), Spazmatism's green fire (aiStyle 8), even inside its box;
		/// a vanilla beam (<see cref="IsVanillaBeam"/>), even when the ray's origin box contains the fighter;
		/// a mod projectile whose hit is a line (<paramref name="lineHit"/>): the caller sets that only when the body rectangles miss, the
		/// recent positions do not explain the hit, and the fighter sits forward along the velocity or the rotation, out past the body.
		/// A ball is never a stream. DD2BetsyFireball (686) stays a ball when its old positions connect outside the current box.
		/// The host only asks it for a HUMAN victim (R29: nothing new for a CPU fighter).
		/// </summary>
		public static bool IsContinuous(int penetrate, int aiStyle, int type, bool lineHit)
		{
			if (penetrate != -1)
				return false;
			if (aiStyle == FlamethrowerAiStyle)
				return true;
			// g29: CursedFlameHostile (96), Spazmatism's green fire (aiStyle 8). A lingering flame, not a ball.
			if (type == 96)
				return true;
			if (IsVanillaBeam(type))
				return true;
			// Balls, rings and old-position trails never: 686, 464, 872, and every other vanilla type that is not a beam above.
			if (type > 0 && type < VanillaProjectileCount)
				return false;
			return lineHit;
		}

		/// <summary>
		/// whoAmI for the private P2-P4 stand-in (<c>HitBridgeDummies</c>). A hook that ignores the argument and writes
		/// <c>Main.player[whoAmI]</c> must not land on the local player. The result is an index below both
		/// <paramref name="maxPlayers"/> and <paramref name="playerLength"/> (Terraria's last <c>Main.player</c> entry is the
		/// server dummy and sits at <c>maxPlayers</c> when the array is one longer), and it is not <paramref name="myPlayer"/>.
		/// The highest such index: slots fill from 0, and the participant registry leases from the top. -1 when the table has
		/// no other slot. The caller must not substitute the local index.
		/// </summary>
		public static int StandInWhoAmI(int myPlayer, int maxPlayers, int playerLength)
		{
			int n = maxPlayers < playerLength ? maxPlayers : playerLength;
			if (n < 1)
				return -1;
			for (int i = n - 1; i >= 0; i--)
				if (i != myPlayer)
					return i;
			return -1;
		}

		private const float Px = MeleeUnits.ToPixels;

		// ======================================================== B1: buffs that are the boss's and the world's mechanics

		/// <summary>BuffID.Horrified, BuffID.TheTongue, BuffID.Shimmer (HitBridgePlayer checks them against BuffID at compile time).</summary>
		public const int BuffHorrified = 37, BuffTheTongue = 38, BuffShimmer = 353;

		/// <summary>
		/// The Wall of Flesh's Horrified and The Tongue, and Shimmer: a decision of the coordinator (they are mechanics of
		/// the boss and of the world, not damage over time), shared with TERRARIA_LOCKOUT.md rule 3. The bridge never
		/// removes them and never makes the fighter immune to them.
		/// </summary>
		public static bool KeepsWorldBuff(int type) => type == BuffHorrified || type == BuffTheTongue || type == BuffShimmer;

		/// <summary>True for a debuff the bridge removes and blocks: a vanilla or modded debuff, except the world's.</summary>
		public static bool StripsBuff(int type, bool[] isDebuff)
			=> type > 0 && type < isDebuff.Length && isDebuff[type] && !KeepsWorldBuff(type);

		/// <summary>Deletes the stripped debuffs from a player's buff list, backwards (DelBuff compacts). Returns how many.</summary>
		public static int StripDebuffs(int[] buffType, bool[] isDebuff, Action<int> delBuff)
		{
			int n = 0;
			for (int i = buffType.Length - 1; i >= 0; i--)
			{
				if (StripsBuff(buffType[i], isDebuff))
				{
					delBuff(i);
					n++;
				}
			}
			return n;
		}

		/// <summary>Makes the player immune (AddBuff returns early) to every stripped debuff. Returns how many were set.</summary>
		public static int ImmunizeAgainstDebuffs(bool[] isDebuff, bool[] buffImmune)
		{
			int n = 0;
			for (int t = 1; t < isDebuff.Length && t < buffImmune.Length; t++)
			{
				if (StripsBuff(t, isDebuff))
				{
					buffImmune[t] = true;
					n++;
				}
			}
			return n;
		}

		// ======================================================== B3: who owns the contact

		/// <summary>The cheap part of "the bridge owns the player": the local player, in single player, alive.</summary>
		public static bool CanOwnHere(bool isLocalPlayer, bool singlePlayer, bool dead) => isLocalPlayer && singlePlayer && !dead;

		/// <summary>
		/// True when Terraria's contact damage must be blocked: only while the bridge is the owner (it translates the
		/// contact of the Active window into a Melee hit) and the enemy's swing is not in its Active phase. Without an owner
		/// (multiplayer, the engine off, a DLL without the bridge, Terraria moving the player) the contact is vanilla's.
		/// </summary>
		public static bool ContactBlocked(bool bridgeOwns, bool swingActive) => bridgeOwns && !swingActive;

		// ======================================================== direction A: N7, N8

		/// <summary>
		/// N7: which item hitboxes may strike enemies. Every item that hits fighters: owned by any fighter (slot 0..3, not
		/// only the local player's slot 0, so a rival's or another slot's projectiles count) or ownerless (slot -1, e.g. a
		/// stage item); the dedupe key of an item is its uid, so an ownerless item needs no slot.
		/// </summary>
		public const int MaxSlots = 4;

		public static bool ItemMayStrike(in MtbHitbox h)
			=> h.OwnerKind == HitBridgeNative.OwnerItem && h.OwnerSlot >= -1 && h.OwnerSlot < MaxSlots;

		/// <summary>The id half of the dedupe key: the item's uid for an item, the slot for a fighter.</summary>
		public static uint OwnerKeyId(in MtbHitbox h) => h.OwnerKind == HitBridgeNative.OwnerItem ? h.ItemUid : (uint)h.OwnerSlot;

		/// <summary>
		/// N8: Terraria damage of a Melee hitbox, or 0 when it rounds to less than 1 (HitInfo.Damage cannot be below 1: such a
		/// hitbox never calls StrikeNPC, so it must not mark the victim as hit either).
		/// </summary>
		public static int ScaledDamage(float meleeDamage, float scale)
		{
			int d = (int)Math.Round(meleeDamage * scale);
			return d < 1 ? 0 : d;
		}

		// ======================================================== direction B: the conversion (N3)

		/// <summary>A Terraria hit, in Terraria's units (pixels, ticks), ready to become a MtbIncomingHit.</summary>
		public struct HitRequest
		{
			public uint ApplyFrame, Seq, Gen, Flags;
			public int Kind, Index, Angle, Growth, BaseKb, SetKb, HitDirection, OriginPxX, OriginPxY;
			/// <summary>The engine slot the hit is for: 0 = the local player's fighter, 1..3 = a CPU dummy (agent:bridge-dummies).</summary>
			public int VictimSlot;
			/// <summary>nana-hits: 0 = the slot's main fighter, 1 = its Nana (HitBridge.OfferTo fills both from the victim index).</summary>
			public int VictimSub;
			/// <summary>Melee HitElement; 0 (Normal) for every Terraria hit except the lava's fallback (Brinstar's acid: fire).</summary>
			public uint Element;
			/// <summary>Melee percent (HitBridgeConfig's curve already applied).</summary>
			public float Percent;
			/// <summary>T10: a weak/small projectile (HitBridgeLogic.IsWeakProjectile): sent with base knockback 0 / growth 0,
			/// which Melee resolves as damage only — Melee's own flinchless hits (Fox's blaster). Log marker only.</summary>
			public bool Flinchless;
			public float SrcPxX, SrcPxY, VelPxX, VelPxY, FighterCenterPxX;
		}

		// ======================================================== direction B: T10 weak projectiles are flinchless

		/// <summary>
		/// T10: a WEAK/small incoming projectile is flinchless like Melee's own flinchless hits (Fox's blaster): the
		/// caller sends it with base knockback 0 / growth 0 and Melee resolves it as damage only — no knockback, no
		/// hitstun, no hitlag (<see cref="BuildIncomingHit"/>; the engine's kb_min is 0, so a 0-knockback hit never
		/// enters the damage state, it only adds the percent). Terraria-free on purpose: the bench runs this file
		/// as shipped, so the projectile's facts arrive as plain values (type, the damage the hit carries, the
		/// sprite size max(width, height) * scale, Terraria's knockback) plus the config values and both override
		/// lists. A non-weak projectile proceeds to the humanoid/boss/unknown source reaction policy.
		/// </summary>
		public static bool IsWeakProjectile(int type, int damage, float sizePx, float knockBack,
										  bool enabled, int weakMaxDamage, float weakMaxSize, float strongMinKnockback,
										  ICollection<int> weakTypes, ICollection<int> strongTypes)
		{
			if (!enabled)
				return false;
			if (strongTypes != null && strongTypes.Contains(type))
				return false;
			if (weakTypes != null && weakTypes.Contains(type))
				return true;
			if (damage <= 0 || !float.IsFinite(sizePx) || sizePx <= 0f || !float.IsFinite(knockBack) || knockBack < 0f
				|| !float.IsFinite(weakMaxSize) || !float.IsFinite(strongMinKnockback) || !(weakMaxSize > 0f))
				return false;
			return damage <= weakMaxDamage && sizePx <= weakMaxSize && !(knockBack >= strongMinKnockback);
		}

		public enum IncomingReaction { Normal, None, Light }

		/// <summary>Weak projectiles take precedence over source rank. Unknown sources keep the baseline.</summary>
		public static IncomingReaction Reaction(bool enabled, bool weakProjectile, bool bossOrMiniboss, bool humanoid)
			=> !enabled ? IncomingReaction.Normal : weakProjectile ? IncomingReaction.None
				: bossOrMiniboss || !humanoid ? IncomingReaction.Normal : IncomingReaction.Light;

		/// <summary>Falco's actual laser: 361 degrees, growth 100, fixed knockback 5, base 0. Damage is preserved.</summary>
		public static void ApplyReaction(ref HitRequest request, IncomingReaction reaction)
		{
			if (reaction == IncomingReaction.None)
			{
				request.Growth = request.BaseKb = request.SetKb = 0;
				request.Flinchless = true;
			}
			else if (reaction == IncomingReaction.Light)
			{
				request.Angle = 361; request.Growth = 100; request.SetKb = 5; request.BaseKb = 0;
			}
		}

		/// <summary>
		/// The Melee hit for a Terraria hit. N3 (the engine's item rule, ftcoll.c:2320-2322, takes the item's velocity as the
		/// launch direction as soon as |vx| passes a threshold, so a fast enemy moving AWAY from the fighter dragged it
		/// toward the enemy): the launch direction comes from the relative position, so the hit always pushes away from the
		/// source. An enemy's or the environment's velocity is not passed (0); a projectile keeps its velocity only when it
		/// points away from the source's side, where it says the same as the position.
		/// </summary>
		public static MtbIncomingHit BuildIncomingHit(in HitRequest r)
		{
			float sx = r.SrcPxX;
			if (r.HitDirection != 0 && Math.Abs(sx - r.FighterCenterPxX) < 2f)
				sx = r.FighterCenterPxX - r.HitDirection * 8f;   // put the source on the side Terraria says the hit came from
			float vx = 0f, vy = 0f;
			if (r.Kind == KindProjectile)
			{
				vy = r.VelPxY;
				float away = r.FighterCenterPxX - sx;
				if (away != 0f && Math.Sign(r.VelPxX) == Math.Sign(away))
					vx = r.VelPxX;
			}
			return new MtbIncomingHit
			{
				ApplyFrame = r.ApplyFrame,
				VictimSlot = r.VictimSlot >= 0 && r.VictimSlot < MaxSlots ? r.VictimSlot : 0,
				VictimSub = r.VictimSub == 1 ? 1 : 0,
				Damage = r.Percent,
				KbAngle = Math.Clamp(r.Angle, 0, 361),
				KbGrowth = (uint)Math.Clamp(r.Growth, 0, 500),
				SetKb = (uint)Math.Clamp(r.SetKb, 0, 500),
				BaseKb = (uint)Math.Clamp(r.BaseKb, 0, 500),
				// Normal for Terraria's hits (Terraria's elements are not Melee's: fire / electric would change the damage
				// state); only the lava's fallback asks for Brinstar's acid element, fire (docs/LAVA_BRINSTAR.md).
				Element = r.Element <= BrinstarAcid.Element ? r.Element : 0,
				HurtHeight = -1,   // the hurtbox nearest to the source
				SrcX = (sx - r.OriginPxX) / Px,
				SrcY = (r.OriginPxY - r.SrcPxY) / Px,
				SrcVelX = vx / Px,
				SrcVelY = -vy / Px,
				Flags = r.Flags,
				SourceKind = (uint)r.Kind,
				SourceIndex = r.Index,
				SourceGen = r.Gen,
				Seq = r.Seq,
			};
		}
	}

	/// <summary>
	/// Terraria's lava as Melee's Brinstar acid (docs/LAVA_BRINSTAR.md). The values are the user's GrZe.dat (yakumono_param
	/// + 0x2C, the 0x24-byte hit descriptor that grZebes_801DCBFC hands to the fighters' stage-hazard path) and PlCo.dat
	/// (ftCommonData + 0x5E4, bury_timer_unk3: the frames before the acid can hit the same fighter again). Melee applies it
	/// through ftColl_8007BAC0 -> ftCo_800C08A0 (ft/ftcoll.c, ft/kinds/ftCommon/ftCo_Bury.c): no shield check, skipped while
	/// the fighter is intangible or invincible, logged as a ground hit (direction = the fighter's facing, angle 90).
	/// </summary>
	public static class BrinstarAcid
	{
		public const uint Damage = 14, KbGrowth = 35, SetKb = 0, BaseKb = 110, Element = 1;   // element 1 = HitElement_Fire
		public const int KbAngle = 90, SfxSeverity = 1, SfxKind = 8;
		/// <summary>PlCo.dat bury_timer_unk3; the game counts it down outside hitlag (Fighter_procUpdate), so a fighter that stays in
		/// the acid is hit every 30 + hitlag frames (36 in the engine tests).</summary>
		public const int RehitFrames = 30;
	}

	/// <summary>
	/// Terraria's floating numbers on a Melee fighter (user request relayed by the coordinator, 2026-10-10, agent:bridge-dummies).
	/// Terraria draws them from Player.Hurt(HurtInfo, bool) (the damage, tModLoader IL_0124: unconditional, after the
	/// immunity and the dodges), Player.UpdateLifeRegen (damage over time, six sites) and Player.HealEffect (healing), always
	/// at the player's own rectangle (position, width, height). A Melee fighter's damage is the Melee HUD's percent and its
	/// Terraria life is pinned, so those numbers are hidden while the player is a Melee fighter the mod moves; a normal
	/// Terraria player (no fighter, TERRARIA GUY, Melee mode off) and a fighter handed back to Terraria (HostOwnsMovement:
	/// mount, rope, hook, bed, chair, the Wall of Flesh's tongue, shimmer, death -- the Terraria player is shown and its life
	/// is real) keep them exactly as vanilla. Mana numbers and the numbers on NPCs are never touched here: a fighter's own
	/// hit on an NPC hides its number by HitInfo.HideCombatText in HitBridge.Strike and NpcDamageProfile.Strike (user request
	/// U03); every other NPC number (Terraria players, projectiles, damage over time) stays vanilla.
	/// </summary>
	public static class FighterCombatText
	{
		/// <summary>True when this player's own floating numbers are hidden.</summary>
		public static bool Hides(bool meleeModeActive, bool hostOwnsMovement) => meleeModeActive && !hostOwnsMovement;

		/// <summary>True when a combat text at (x, y, w, h) is the hidden player's own (its rectangle at the moment of the text).</summary>
		public static bool IsPlayersOwn(int x, int y, int w, int h, int px, int py, int pw, int ph) => x == px && y == py && w == pw && h == ph;
	}

	/// <summary>One lava rectangle in Melee units (mtb.h MtbLavaRect): inside when x0 &lt;= x &lt;= x1 and yBottom &lt;= y &lt; yTop.</summary>
	public struct LavaRectUnits
	{
		public float X0, X1, YBottom, YTop;
	}

	/// <summary>The lava around the fighter, as rectangles for the engine (Terraria-free: the tiles come through a delegate).</summary>
	public static class LavaGeometry
	{
		/// <summary>Lava amount of tile (i, j): 0..255 (Tile.LiquidAmount when its liquid is lava), 0 when there is none.</summary>
		public delegate int LavaAmountFn(int i, int j);

		public const int TilePx = 16;

		private static readonly List<(int I, float TopPx, float BottomPx)> _cols = new();
		private static readonly Comparison<(int I, float TopPx, float BottomPx)> ByRunThenColumn = (a, b) =>
			a.TopPx != b.TopPx ? a.TopPx.CompareTo(b.TopPx) : a.BottomPx != b.BottomPx ? a.BottomPx.CompareTo(b.BottomPx) : a.I.CompareTo(b.I);

		/// <summary>
		/// Tiles i0..i1, j0..j1 (Terraria +Y down). A column's run of consecutive lava tiles is one rectangle: its top is the
		/// liquid surface of the run's first tile (LiquidAmount / 255 of the tile, filled from the bottom), its bottom the
		/// run's last tile's bottom. Neighbouring columns with the same top and bottom are merged. Converted with the engine's
		/// origin (TileCollision.PxToUnitsX/Y: +Y flips). Returns how many were written (at most outRects.Length).
		/// </summary>
		public static int Build(LavaAmountFn lavaAt, int i0, int i1, int j0, int j1, int originPxX, int originPxY, float pxPerUnit,
		                        LavaRectUnits[] outRects)
		{
			int n = 0;
			bool haveOpen = false;
			float openTop = 0f, openBottom = 0f;
			int openI0 = 0, openI1 = 0;
			// One pass per column, top to bottom; a run closes on a tile without lava.
			List<(int I, float TopPx, float BottomPx)> cols = _cols;   // reused: this runs after every engine step
			cols.Clear();
			for (int i = i0; i <= i1; i++)
			{
				int j = j0;
				while (j <= j1)
				{
					int a = lavaAt(i, j);
					if (a <= 0) { j++; continue; }
					float top = j * TilePx + TilePx - a * (float)TilePx / 255f;
					int k = j + 1;
					while (k <= j1 && lavaAt(i, k) > 0) k++;
					cols.Add((i, top, k * (float)TilePx));
					j = k;
				}
			}
			// Merge horizontal neighbours with the same run (sorted by I already).
			cols.Sort(ByRunThenColumn);
			foreach (var c in cols)
			{
				if (haveOpen && c.TopPx == openTop && c.BottomPx == openBottom && c.I == openI1 + 1)
				{
					openI1 = c.I;
					continue;
				}
				if (haveOpen && !Emit(openI0, openI1, openTop, openBottom, originPxX, originPxY, pxPerUnit, outRects, ref n))
					return n;
				haveOpen = true; openI0 = openI1 = c.I; openTop = c.TopPx; openBottom = c.BottomPx;
			}
			if (haveOpen)
				Emit(openI0, openI1, openTop, openBottom, originPxX, originPxY, pxPerUnit, outRects, ref n);
			return n;
		}

		private static bool Emit(int iA, int iB, float topPx, float bottomPx, int ox, int oy, float px, LavaRectUnits[] o, ref int n)
		{
			if (n >= o.Length)
				return false;
			o[n++] = new LavaRectUnits
			{
				X0 = (iA * TilePx - ox) / px,
				X1 = ((iB + 1) * TilePx - ox) / px,
				YBottom = (oy - bottomPx) / px,
				YTop = (oy - topPx) / px,
			};
			return true;
		}

		// ---------------------------------------------------------------- columns left out for protected fighters (g11-incoming-damage, M1)

		private static readonly List<LavaRectUnits> _cutA = new(), _cutB = new();
		private static readonly List<(LavaRectUnits R, float Dist, int Order)> _cutRank = new();

		/// <summary>
		/// R19 / R10 for the lava: the device tests ONE point (the fighter's position) against EVERY strip it was given, so the strips that
		/// another fighter's window brings (a CPU, another human, the lab rival, up to ~8 tiles away) also reach a human whose shield is up or
		/// whose recovery window runs. This takes from every strip the column [x - half, x + half] of each such fighter (<paramref name="cutX"/>,
		/// <paramref name="cutHalf"/>: Melee units, half = the most it can move before the next step). The native device stays as it is. The price:
		/// a fighter standing exactly in a protected one's column gets no acid for that step. Pieces that do not fit in
		/// <paramref name="rects"/> are dropped, the farthest (horizontally) from every fighter in <paramref name="keepX"/> first.
		/// Returns the new count; <paramref name="dropped"/> how many pieces did not fit.
		/// </summary>
		public static int CutColumns(LavaRectUnits[] rects, int n, float[] cutX, float[] cutHalf, int nCuts, float[] keepX, int nKeep, out int dropped)
		{
			dropped = 0;
			if (nCuts <= 0 || n <= 0)
				return n;
			List<LavaRectUnits> cur = _cutA, next = _cutB;
			cur.Clear();
			for (int i = 0; i < n; i++)
				cur.Add(rects[i]);
			for (int c = 0; c < nCuts; c++)
			{
				float lo = cutX[c] - cutHalf[c], hi = cutX[c] + cutHalf[c];
				next.Clear();
				foreach (LavaRectUnits r in cur)
				{
					if (r.X1 < lo || r.X0 > hi)
					{
						next.Add(r);
						continue;
					}
					if (r.X0 < lo)
						next.Add(new LavaRectUnits { X0 = r.X0, X1 = lo, YBottom = r.YBottom, YTop = r.YTop });
					if (r.X1 > hi)
						next.Add(new LavaRectUnits { X0 = hi, X1 = r.X1, YBottom = r.YBottom, YTop = r.YTop });
				}
				(cur, next) = (next, cur);
			}
			int count = cur.Count;
			if (count > rects.Length)
			{
				_cutRank.Clear();
				for (int i = 0; i < count; i++)
				{
					LavaRectUnits r = cur[i];
					float d = nKeep > 0 ? float.MaxValue : 0f;
					for (int k = 0; k < nKeep; k++)
						d = Math.Min(d, keepX[k] < r.X0 ? r.X0 - keepX[k] : keepX[k] > r.X1 ? keepX[k] - r.X1 : 0f);
					_cutRank.Add((r, d, i));
				}
				_cutRank.Sort((a, b) => a.Dist != b.Dist ? a.Dist.CompareTo(b.Dist) : a.Order.CompareTo(b.Order));
				_cutRank.RemoveRange(rects.Length, count - rects.Length);
				_cutRank.Sort((a, b) => a.Order.CompareTo(b.Order));
				dropped = count - rects.Length;
				count = rects.Length;
				for (int i = 0; i < count; i++)
					rects[i] = _cutRank[i].R;
				return count;
			}
			for (int i = 0; i < count; i++)
				rects[i] = cur[i];
			return count;
		}

		// ---------------------------------------------------------------- every fighter (agent:bridge-dummies)

		/// <summary>One window of tiles (inclusive), Terraria +Y down: the tiles looked at around one fighter.</summary>
		public struct TileWindow
		{
			public int I0, I1, J0, J1;
		}

		/// <summary>What <see cref="BuildWindows"/> did: rectangles found in the union, written, and left out by the cap.</summary>
		public struct WindowsResult
		{
			public int Found, Written, Dropped;
			/// <summary>When some were left out: the distance (px) to the nearest fighter of the nearest one left out.</summary>
			public float NearestDroppedPx;
		}

		private static readonly List<(int I, float TopPx, float BottomPx)> _wcols = new();
		private static readonly List<(int I0, int I1, float TopPx, float BottomPx, float Dist)> _wrects = new();
		private static readonly List<(int J0, int J1)> _spans = new();

		/// <summary>
		/// The lava of the UNION of several windows (one per live fighter: the local fighter and every slot 1..3), as one list of
		/// rectangles, with <see cref="Build"/>'s own rules (a column's run of lava tiles is one rectangle, its top the liquid
		/// surface of the run's first tile, horizontal neighbours with the same run merged; a run is cut at the edge of the
		/// union). Overlapping windows give each tile once. More rectangles than <paramref name="outRects"/> holds (the engine's
		/// 64): the ones NEAREST to a fighter's feet (point-to-rectangle distance in pixels, ties by depth then column) are kept,
		/// so a far or deep strip is what the cap leaves out, never one under a fighter; the caller logs the trim. The written
		/// rectangles are sorted as <see cref="Build"/> sorts them. Feet: world pixels, pairs (x, y).
		/// </summary>
		public static WindowsResult BuildWindows(LavaAmountFn lavaAt, TileWindow[] windows, int nWindows, float[] feetPx, int nFeet,
		                                         int originPxX, int originPxY, float pxPerUnit, LavaRectUnits[] outRects)
		{
			var res = new WindowsResult();
			List<(int I, float TopPx, float BottomPx)> cols = _wcols;
			cols.Clear();
			if (nWindows <= 0)
				return res;
			int iMin = int.MaxValue, iMax = int.MinValue;
			for (int w = 0; w < nWindows; w++)
			{
				iMin = Math.Min(iMin, windows[w].I0);
				iMax = Math.Max(iMax, windows[w].I1);
			}
			for (int i = iMin; i <= iMax; i++)
			{
				// this column's spans: the j ranges of the windows that cover it, merged when they overlap or touch
				_spans.Clear();
				for (int w = 0; w < nWindows; w++)
					if (i >= windows[w].I0 && i <= windows[w].I1 && windows[w].J0 <= windows[w].J1)
						_spans.Add((windows[w].J0, windows[w].J1));
				if (_spans.Count == 0)
					continue;
				_spans.Sort((a, b) => a.J0 != b.J0 ? a.J0.CompareTo(b.J0) : a.J1.CompareTo(b.J1));
				int s0 = _spans[0].J0, s1 = _spans[0].J1;
				for (int k = 1; k <= _spans.Count; k++)
				{
					if (k < _spans.Count && _spans[k].J0 <= s1 + 1)
					{
						s1 = Math.Max(s1, _spans[k].J1);
						continue;
					}
					int j = s0;
					while (j <= s1)
					{
						int a = lavaAt(i, j);
						if (a <= 0) { j++; continue; }
						float top = j * TilePx + TilePx - a * (float)TilePx / 255f;
						int e = j + 1;
						while (e <= s1 && lavaAt(i, e) > 0) e++;
						cols.Add((i, top, e * (float)TilePx));
						j = e;
					}
					if (k < _spans.Count)
					{
						s0 = _spans[k].J0;
						s1 = _spans[k].J1;
					}
				}
			}
			cols.Sort(ByRunThenColumn);
			List<(int I0, int I1, float TopPx, float BottomPx, float Dist)> rects = _wrects;
			rects.Clear();
			bool haveOpen = false;
			float openTop = 0f, openBottom = 0f;
			int openI0 = 0, openI1 = 0;
			foreach (var c in cols)
			{
				if (haveOpen && c.TopPx == openTop && c.BottomPx == openBottom && c.I == openI1 + 1)
				{
					openI1 = c.I;
					continue;
				}
				if (haveOpen)
					rects.Add((openI0, openI1, openTop, openBottom, NearestFeetPx(openI0, openI1, openTop, openBottom, feetPx, nFeet)));
				haveOpen = true; openI0 = openI1 = c.I; openTop = c.TopPx; openBottom = c.BottomPx;
			}
			if (haveOpen)
				rects.Add((openI0, openI1, openTop, openBottom, NearestFeetPx(openI0, openI1, openTop, openBottom, feetPx, nFeet)));
			res.Found = rects.Count;
			int cap = outRects.Length;
			if (rects.Count > cap)
			{
				// keep the nearest; then back to Build's order for the engine
				rects.Sort((a, b) => a.Dist != b.Dist ? a.Dist.CompareTo(b.Dist) : a.TopPx != b.TopPx ? a.TopPx.CompareTo(b.TopPx) : a.I0.CompareTo(b.I0));
				res.Dropped = rects.Count - cap;
				res.NearestDroppedPx = rects[cap].Dist;
				rects.RemoveRange(cap, rects.Count - cap);
				rects.Sort((a, b) => a.TopPx != b.TopPx ? a.TopPx.CompareTo(b.TopPx) : a.BottomPx != b.BottomPx ? a.BottomPx.CompareTo(b.BottomPx) : a.I0.CompareTo(b.I0));
			}
			int n = 0;
			foreach (var r in rects)
				Emit(r.I0, r.I1, r.TopPx, r.BottomPx, originPxX, originPxY, pxPerUnit, outRects, ref n);
			res.Written = n;
			return res;
		}

		/// <summary>Pixels from the nearest fighter's feet to the strip (columns iA..iB, top..bottom); 0 when inside.</summary>
		private static float NearestFeetPx(int iA, int iB, float topPx, float bottomPx, float[] feetPx, int nFeet)
		{
			float best = float.MaxValue;
			float l = iA * TilePx, r = (iB + 1) * TilePx;
			for (int f = 0; f < nFeet; f++)
			{
				float x = feetPx[2 * f], y = feetPx[2 * f + 1];
				float dx = Math.Max(Math.Max(l - x, 0f), x - r);
				float dy = Math.Max(Math.Max(topPx - y, 0f), y - bottomPx);
				best = Math.Min(best, MathF.Sqrt(dx * dx + dy * dy));
			}
			return best;
		}
	}

	/// <summary>
	/// R19: is the fighter's shield bubble up? Melee's own flag is Fighter.x221B_b0: Fighter_ChangeMotionState clears it on every motion
	/// change (ft/fighter.c:1057) and ftColl_8007B1B8 sets it again (ft/ftcoll.c:2635-2646) from the shield motions: GuardOn 178,
	/// Guard 179, GuardSetOff 181 and GuardReflect 182, which is where pressing L from neutral really lands first (the shield start
	/// with the power-shield reflect window, ftCo_80093A50, ft/kinds/ftCommon/ftCo_Guard.c:937-953; 8 frames, then Guard). GuardOff 180
	/// clears it, and a break (ftCo_Guard.c:421-428) leaves it down; so "shield ACTIVE" is those motions with shield health left,
	/// which is what the host can read (MtbFighterState.ActionState / ShieldHealth). Yoshi has his own motions for the same
	/// (ft/kinds/ftYoshi/forward.h:55-59, ftyoshiguard.c): GuardOn_0 341, GuardHold 342, GuardDamage 344 and GuardOn_1 345 (his start);
	/// GuardOff 343 is down. Link's passive aerial shield and counters (Marth, Roy) set the same flag from other motions and are
	/// NOT this shield. The state is read after a step and the hit it gates is judged inside the NEXT step, after that step's input:
	/// the verdict can differ for one frame when the player presses or releases the shield exactly then (the rule never lets a hit
	/// through that the engine would stop on a steady shield; on the release frame it stops one the engine would have applied).
	/// Measured against the real engine for the 26 fighters by tests/incoming (EngineProbe).
	/// </summary>
	public static class ShieldRule
	{
		public const int FighterKindYoshi = 14;   // Ft_Kind_Yoshi (ft/forward.h:92-107)
		public const int GuardOn = 178, Guard = 179, GuardOff = 180, GuardSetOff = 181, GuardReflect = 182;
		public const int YoshiGuardOn = 341, YoshiGuardHold = 342, YoshiGuardOff = 343, YoshiGuardDamage = 344, YoshiGuardOn1 = 345;

		public static bool IsRaised(bool exists, int fighterKind, int actionState, float shieldHealth)
		{
			if (!exists || !(shieldHealth > 0f))
				return false;
			if (fighterKind == FighterKindYoshi)
				return actionState == YoshiGuardOn || actionState == YoshiGuardHold || actionState == YoshiGuardDamage || actionState == YoshiGuardOn1;
			return actionState == GuardOn || actionState == Guard || actionState == GuardSetOff || actionState == GuardReflect;
		}
	}

	/// <summary>
	/// R10 (pure): which fighter the acid hit during the step that just ran. The acid is the engine's own device, so the bridge never
	/// sees its hit; the host judges it from two facts: the fighter stood in the strips that were in force (mtb_resid3.c, mtbr3_lava_cb:
	/// its position inside one of the rectangles, x0 &lt;= x &lt;= x1 and yBottom &lt;= y &lt; yTop; before or after the step, because the acid
	/// throws it up and out) AND its percent rose by the acid's damage. The second fact matters: the device answers "inside" for a
	/// fighter it cannot hurt (intangible in a roll, a spot dodge or an air dodge, or invincible: docs/LAVA_BRINSTAR.md), and that one
	/// must not get the recovery window, which is immunity to everything from Terraria. The percent field rises in Stamina too
	/// (the engine keeps the damage as percent and takes the same amount from HpLeft). Fed with the strips sent after the step before
	/// (<see cref="RememberStrips"/>) and each fighter's place and percent then (<see cref="RememberFighter"/>).
	/// </summary>
	public sealed class AcidWatch
	{
		/// <summary>The rise of percent that counts as an acid hit: the descriptor's damage, less one for rounding.</summary>
		public const float MinRise = BrinstarAcid.Damage - 1f;

		private readonly LavaRectUnits[] _rects = new LavaRectUnits[64];
		private int _n;
		private readonly float[] _x = new float[HitBridgeLogic.MaxSlots], _y = new float[HitBridgeLogic.MaxSlots], _pct = new float[HitBridgeLogic.MaxSlots];
		private readonly bool[] _known = new bool[HitBridgeLogic.MaxSlots];

		public bool HasStrips => _n > 0;

		public void Clear()
		{
			_n = 0;
			Array.Clear(_known, 0, _known.Length);
		}

		public void RememberStrips(LavaRectUnits[] sent, int n)
		{
			_n = Math.Clamp(n, 0, _rects.Length);
			Array.Copy(sent, _rects, _n);
		}

		public void RememberFighter(int slot, bool present, float x, float y, float percent)
		{
			if ((uint)slot >= (uint)_known.Length)
				return;
			_known[slot] = present;
			_x[slot] = x;
			_y[slot] = y;
			_pct[slot] = percent;
		}

		/// <summary>The fighter is at (x, y) now (when <paramref name="present"/>); did it stand in the strips of the last step?</summary>
		public bool Stood(int slot, bool present, float x, float y)
			=> _n > 0 && (uint)slot < (uint)_known.Length && present && (Inside(x, y) || (_known[slot] && Inside(_x[slot], _y[slot])));

		/// <summary>The acid hit this fighter: it stood in the strips AND its percent (now <paramref name="percent"/>) rose by <see cref="MinRise"/> since the step before.</summary>
		public bool Hit(int slot, bool present, float x, float y, float percent)
			=> Stood(slot, present, x, y) && _known[slot] && percent - _pct[slot] >= MinRise;

		public bool Inside(float x, float y)
		{
			for (int i = 0; i < _n; i++)
			{
				LavaRectUnits r = _rects[i];
				if (x >= r.X0 && x <= r.X1 && y >= r.YBottom && y < r.YTop)
					return true;
			}
			return false;
		}
	}

	/// <summary>Where a Terraria hit came from, for the one-hit-per-source rules.</summary>
	public readonly struct HitSourceId : IEquatable<HitSourceId>
	{
		public readonly int Kind, Index, Penetrate;
		public readonly uint Serial;
		/// <summary>boss-hits-debuffs-team: a stream or a continuous beam (<see cref="HitBridgeLogic.IsContinuous"/>) hitting a human fighter:
		/// see <see cref="HitTickBrain.ContinuousRehitFrames"/>.</summary>
		public readonly bool Continuous;

		public HitSourceId(int kind, int index, uint serial, int penetrate, bool continuous = false)
		{
			Kind = kind;
			Index = index;
			Serial = serial;
			Penetrate = penetrate;
			Continuous = continuous;
		}

		public static HitSourceId Npc(int whoAmI) => new(HitBridgeLogic.KindNpc, whoAmI, 0, 0);
		public static HitSourceId Projectile(int whoAmI, uint serial, int penetrate, bool continuous = false)
			=> new(HitBridgeLogic.KindProjectile, whoAmI, serial, penetrate, continuous);
		public static HitSourceId Tiles() => new(HitBridgeLogic.KindEnvironment, 0, 0, 0);
		public static HitSourceId Lava() => new(HitBridgeLogic.KindEnvironment, 1, 0, 0);

		public bool Equals(HitSourceId o) => Kind == o.Kind && Index == o.Index && Serial == o.Serial && Penetrate == o.Penetrate && Continuous == o.Continuous;
		public override bool Equals(object o) => o is HitSourceId k && Equals(k);
		public override int GetHashCode() => HashCode.Combine(Kind, Index, Serial, Penetrate, Continuous);
		public override string ToString() => Kind switch
		{
			HitBridgeLogic.KindTerrarian => $"Terrarian #{Index} use {Serial}",
			HitBridgeLogic.KindNpc => $"npc #{Index}",
			HitBridgeLogic.KindProjectile => $"projectile #{Index} serial {Serial} penetrate {Penetrate}" + (Continuous ? " (stream/beam)" : ""),
			_ => Index == 1 ? "lava" : "tiles",
		};
	}

	/// <summary>
	/// Direction B, B2: ONE Melee hit per Terraria tick, and a source is "spent" only by a hit that landed.
	///
	/// Every Terraria hit of a tick (several NPCs, or the segments of one boss, a projectile, the spikes) is OFFERED during
	/// the tick; at the end of the tick <see cref="Flush"/> queues exactly one: the one with the most knockback (Player.Hurt's
	/// knockback argument), the most damage on a tie, the first offered on a further tie. The engine adds the damage of every
	/// hit of a step (up to its log of 20), so queueing them all stacked 3 % per segment into one step.
	///
	/// Spending (the "this swing / projectile / spike window already hit" memory):
	///  - the others offered in the same tick are spent at once: they lost the arbitration, like the hits Terraria's own
	///    invincibility frames swallow after the first one;
	///  - the winner is spent when the engine accepted it, and given back if the engine REJECTS it later: shield up,
	///    intangible, invincible, damage log full, expired (read from the engine's counters after the step, see
	///    <see cref="Resolve"/>). A queue the engine refuses (-63) spends nothing at all.
	///  - D-coord-hit-arbiter (1), applied by agent:bridge-dummies: the losers of that tick are given back TOGETHER with the
	///    winner whenever the winner is not applied (they only lost to a hit that never landed); an applied winner keeps them
	///    spent.
	///  - boss-hits-debuffs-team: a stream or a continuous beam is never spent and spends no loser (<see cref="ContinuousRehitFrames"/>).
	/// One brain per victim: <see cref="HitVictimSet"/> holds one for the local fighter (engine slot 0) and one per CPU dummy
	/// (slots 1..3), so every victim has its own one-hit-per-tick arbiter and its own spent memory.
	/// At most one engine hit is in flight: a tick that ends with one unresolved queues nothing and spends nothing. The same
	/// when the engine still holds hits it did not drain (MtbHitStats.Pending != 0: only the bridge queues hits, so that never
	/// happens in play): the verdict read from the engine's counters must belong to the bridge's own hit alone.
	/// </summary>
	public sealed class HitTickBrain
	{
		public delegate int ApplyHitFn(ref MtbIncomingHit hit);

		/// <summary>Countered (d2d-reflect, MTB v2.47): a counter bubble took the hit and answered it (Marth's / Roy's counter, Peach's
		/// Toad): the source is spent like an applied hit (the counter consumed it), but nothing was received, so no recovery window.</summary>
		/// <summary>native-v249 (row 18, MTB v2.49): ShieldHit, a shield-only hit the engine recorded on the raised Guard shield (Melee's shield
		/// damage and shieldstun): the source is spent like an applied hit and the shield window (<see cref="ShieldWindowFrames"/>) starts.</summary>
		public enum Fate { None, Pending, Applied, Shielded, Intangible, Invincible, LogFull, Expired, Lost, TimedOut, Countered, ShieldHit }

		/// <summary>native-v249 (row 18): the user's window after a Terraria hit recorded on the shield (2 s at first; hotfix 2026-10-15: the user
		/// asked for 1 second): no Terraria hit is offered to that
		/// victim meanwhile (shielding or not), so however many enemies attack, at most one hit is registered per window.</summary>
		public const int ShieldWindowFrames = 60;

		/// <summary>
		/// boss-hits-debuffs-team (the task's "short re-hit, ~10 frames"): a stream or a continuous beam (<see cref="HitSourceId.Continuous"/>) is
		/// never spent (Terraria's flamethrower and rays hit a player again and again: Player.Hurt's own re-hit is 40 frames), it neither starts
		/// nor waits for the shared recovery window (<see cref="NpcHitInvulnerabilityFrames"/>: the fire lands between the body's hits), and
		/// every stream and beam together hit one victim at most once per this many frames after one of them landed (however many flames
		/// overlap it). Balls, contacts, tiles and lava keep their rules; the shield window refuses streams too.
		/// </summary>
		public const int ContinuousRehitFrames = 10;

		/// <summary>An unresolved hit is given up after this many resolutions (engine steps).</summary>
		public const int MaxInflightSteps = 6;

		public struct FlushResult
		{
			public bool HadCandidates, Queued, Busy;
			/// <summary>mtb_apply_hit's return code (0 = queued) when it was called.</summary>
			public int Rc;
			public int Candidates, Superseded;
			public HitSourceId Winner;
			public float WinnerKnockback;
			public int WinnerDamage;
			/// <summary>The winner after ApplyFrame was written and apply returned. The log reads this on a -61.</summary>
			public MtbIncomingHit Hit;
			/// <summary>MtbHitStats.Frame at this flush (native s_next_frame). apply_frame may be at most 4 steps later.</summary>
			public uint NextFrame;
		}

		private struct Candidate
		{
			public HitSourceId Src;
			public MtbIncomingHit Hit;
			public float Knockback;
			public int Damage;
		}

		private readonly bool[] _npcSpent;
		// One entry per projectile index plus one for the current weapon swing.
		private Dictionary<int, (uint Serial, uint Frame)> _pvp;
		private readonly HashSet<(int WhoAmI, uint Serial, int Penetrate)> _projSpent = new();
		private uint _tileFrame = uint.MaxValue, _lavaFrame = uint.MaxValue;
		private readonly List<Candidate> _cands = new();

		private bool _inflight;
		private HitSourceId _inSrc;
		private MtbHitStats _inBefore;
		/// <summary>The victim's "countered" counter (MtbDeflectStats.Countered, v2.47) when the hit in flight was queued; 0 without the seam.</summary>
		private uint _inCounteredBefore;
		private int _inAge;
		private uint _inFrame, _protectedFrom;
		private uint _shieldFrom;      // native-v249 (row 18): the shield window, its start and length (0: none)
		private int _shieldFrames;
		private uint _contFrom;        // boss-hits-debuffs-team: the streams' and beams' cadence, its start and length (0: none)
		private int _contFrames;
		private bool _inContinuous;    // the hit in flight is a stream's or a beam's
		private int _inProtectionFrames, _protectionFrames;
		/// <summary>Recovery after an applied Terraria hit; zero preserves the original bridge rules. Enemy contacts and projectiles
		/// always start it; with <see cref="ProtectsAllSources"/> tiles and spikes do too, but lava never does (row 19).</summary>
		private int _npcHitInvulnerabilityFrames;
		public int NpcHitInvulnerabilityFrames
		{
			get => _npcHitInvulnerabilityFrames;
			set
			{
				_npcHitInvulnerabilityFrames = Math.Clamp(value, 0, 600);
				if (_npcHitInvulnerabilityFrames == 0) _protectionFrames = _inProtectionFrames = 0;
			}
		}
		/// <summary>
		/// R10: true for a human fighter's victim slot (the local fighter and P2-P4). Then the recovery window is ONE timer shared by every
		/// Terraria source: an applied tile, spike or trap hit starts the same window as an enemy contact or a projectile, and while
		/// it runs none of them is offered; lava neither starts nor respects this window. New hits cannot extend it. False (CPU dummies, R29: a
		/// CPU fighter gets nothing new from this) keeps the original rule, where only enemy contacts and projectiles start and respect it.
		/// </summary>
		public bool ProtectsAllSources { get; set; }
		public bool IsNpcProtected(uint frame) => _protectionFrames > 0 && unchecked(frame - _protectedFrom) < (uint)_protectionFrames;
		/// <summary>native-v249 (row 18): inside the 2 s that follow a Terraria hit recorded on this victim's shield.</summary>
		public bool IsShieldWindow(uint frame) => _shieldFrames > 0 && unchecked(frame - _shieldFrom) < (uint)_shieldFrames;
		/// <summary>boss-hits-debuffs-team: inside the <see cref="ContinuousRehitFrames"/> that follow a stream's or a beam's hit on this victim.</summary>
		public bool IsContinuousWindow(uint frame) => _contFrames > 0 && unchecked(frame - _contFrom) < (uint)_contFrames;
		/// <summary>The engine applied a hit of its own on this victim at <paramref name="frame"/> (Brinstar's acid, HitBridgeLava): the shared window starts.</summary>
		public void GrantProtection(uint frame)
		{
			if (!ProtectsAllSources || _npcHitInvulnerabilityFrames <= 0)
				return;
			_protectedFrom = frame;
			_protectionFrames = _npcHitInvulnerabilityFrames;
		}
		// PlCo.dat colanim 9 repeats waits 1, 6, 1, 3 (lb_80014258): preserve its 11-frame flash cadence.
		public bool HideNpcProtectedModel(uint frame) => IsNpcProtected(frame) && unchecked(frame - _protectedFrom) % 11u >= 7u;
		public void ClearNpcProtection()
		{
			_protectionFrames = 0;
			_contFrames = 0;   // boss-hits-debuffs-team: a new life starts without the streams' cadence too
			_shieldFrames = 0;   // nor the last life's shield window
		}
		/// <summary>The sources that start and respect the recovery window on every fighter, CPU ones too: an enemy, a projectile and the Terrarian's
		/// own attacks (user 2026-12-26: his swings, shots and summons follow the enemies' rule, or every one of them connects).</summary>
		private static bool NpcSource(in HitSourceId id) => id.Kind is HitBridgeLogic.KindNpc or HitBridgeLogic.KindProjectile or HitBridgeLogic.KindTerrarian;
		/// <summary>True when this source starts the shared window and is refused while it runs. Never a stream or a beam
		/// (boss-hits-debuffs-team: <see cref="ContinuousRehitFrames"/>).</summary>
		private bool SharesWindow(in HitSourceId id) => !id.Continuous && (NpcSource(id) || (ProtectsAllSources && id.Kind == HitBridgeLogic.KindEnvironment && id.Index != 1));
		// D-coord-hit-arbiter (1): the losers of the tick whose winner is in flight, given back with it if it is not applied.
		private readonly List<HitSourceId> _inLosers = new();

		/// <summary>Counters for the log and the bench.</summary>
		public int Offered, Queued, Superseded, QueueRefused, Busy;
		/// <summary>Losers given back because their tick's winner was not applied (D-coord-hit-arbiter (1)).</summary>
		public int LosersReturned;
		public readonly int[] FateCount = new int[Enum.GetValues(typeof(Fate)).Length];

		public HitTickBrain(int npcSlots)
		{
			_npcSpent = new bool[npcSlots];
		}

		public bool InFlight => _inflight;
		internal HitSourceId LastQueued => _inSrc;
		public int CandidateCount => _cands.Count;
		public bool IsNpcSpent(int whoAmI) => (uint)whoAmI < (uint)_npcSpent.Length && _npcSpent[whoAmI];

		public void Reset()
		{
			Array.Clear(_npcSpent, 0, _npcSpent.Length);
			_projSpent.Clear();
			_pvp?.Clear();
			_tileFrame = _lavaFrame = uint.MaxValue;
			_cands.Clear();
			_inflight = false;
			_inLosers.Clear();
			_protectionFrames = _inProtectionFrames = 0;
			_shieldFrames = 0;
			_contFrames = 0;
			_inContinuous = false;
			Offered = Queued = Superseded = QueueRefused = Busy = LosersReturned = 0;
			Array.Clear(FateCount, 0, FateCount.Length);
		}

		// ---------------------------------------------------------------- the spent memory

		public bool IsSpent(in HitSourceId id, uint frame, int windowFrames)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc:
					return IsNpcSpent(id.Index);
				case HitBridgeLogic.KindTerrarian:
					return _pvp != null && _pvp.TryGetValue(id.Index, out var lastHit)
						&& lastHit.Serial == id.Serial && unchecked(frame - lastHit.Frame) < (uint)Math.Max(1, windowFrames);
				case HitBridgeLogic.KindProjectile:
					return !id.Continuous && _projSpent.Contains((id.Index, id.Serial, id.Penetrate));   // a stream / beam is never spent
				default:
				{
					uint last = id.Index == 1 ? _lavaFrame : _tileFrame;
					return last != uint.MaxValue && frame - last < (uint)Math.Max(1, windowFrames);
				}
			}
		}

		private void Spend(in HitSourceId id, uint frame)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc:
					if ((uint)id.Index < (uint)_npcSpent.Length) _npcSpent[id.Index] = true;
					break;
				case HitBridgeLogic.KindTerrarian:
					(_pvp ??= new())[id.Index] = (id.Serial, frame);
					break;
				case HitBridgeLogic.KindProjectile:
					if (!id.Continuous)
						_projSpent.Add((id.Index, id.Serial, id.Penetrate));
					break;
				default:
					if (id.Index == 1) _lavaFrame = frame; else _tileFrame = frame;
					break;
			}
		}

		private void Unspend(in HitSourceId id)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc:
					if ((uint)id.Index < (uint)_npcSpent.Length) _npcSpent[id.Index] = false;
					break;
				case HitBridgeLogic.KindTerrarian:
					_pvp?.Remove(id.Index);
					break;
				case HitBridgeLogic.KindProjectile:
					_projSpent.Remove((id.Index, id.Serial, id.Penetrate));
					break;
				default:
					if (id.Index == 1) _lavaFrame = uint.MaxValue; else _tileFrame = uint.MaxValue;   // its window had expired when it was offered
					break;
			}
		}

		/// <summary>An enemy left the Active phase of its swing (or is gone): its next swing may hit again.</summary>
		public void ClearNpcSpent(int whoAmI)
		{
			if ((uint)whoAmI < (uint)_npcSpent.Length)
				_npcSpent[whoAmI] = false;
		}

		/// <summary>Forgets the spent projectiles for which <paramref name="gone"/> is true (the instance is gone).</summary>
		public void ForgetProjectiles(Predicate<(int WhoAmI, uint Serial, int Penetrate)> gone) => _projSpent.RemoveWhere(gone);

		// ---------------------------------------------------------------- one tick

		/// <summary>A Terraria hit of this tick. False (nothing recorded) when its source is spent or this tick already has that projectile.</summary>
		public bool Offer(in HitSourceId id, in MtbIncomingHit hit, float knockback, int terrariaDamage, uint frame, int windowFrames)
		{
			if ((SharesWindow(id) && IsNpcProtected(frame)) || (id.Continuous && IsContinuousWindow(frame)) || IsSpent(id, frame, windowFrames))
				return false;
			// native-v249 (row 18): the shield window refuses every enemy / projectile hit (streams and beams included) and every shield-only hit
			if ((SharesWindow(id) || id.Continuous || (hit.Flags & HitBridgeNative.HiShieldOnly) != 0) && IsShieldWindow(frame))
				return false;
			// traps-switches: the identity is spent only when the flush queues the hit. Until then a second OnKill, or OnKill and the
			// tick's sample of a dart that is still active, would both become candidates. One projectile is one candidate.
			if ((id.Kind == HitBridgeLogic.KindProjectile || id.Kind == HitBridgeLogic.KindTerrarian) && AlreadyOffered(id))
				return false;
			_cands.Add(new Candidate { Src = id, Hit = hit, Knockback = float.IsNaN(knockback) ? 0f : knockback, Damage = terrariaDamage });
			Offered++;
			return true;
		}

		private bool AlreadyOffered(in HitSourceId id)
		{
			for (int i = 0; i < _cands.Count; i++)
				if (_cands[i].Src.Equals(id))
					return true;
			return false;
		}

		private static bool Beats(in Candidate a, in Candidate b)
			=> a.Knockback > b.Knockback || (a.Knockback == b.Knockback && a.Damage > b.Damage);

		/// <summary>
		/// The tick is over: queue at most one of the offered hits (see the class comment). Clears the offers.
		/// <paramref name="blocked"/>: another victim's hit holds the engine (<see cref="HitVictimSet"/> with a DLL whose counters
		/// are global only): the same as busy, nothing queued and nothing spent.
		/// </summary>
		public FlushResult Flush(uint frame, ApplyHitFn apply, in MtbHitStats statsBefore, bool blocked = false, uint counteredBefore = 0)
		{
			var res = new FlushResult { Candidates = _cands.Count };
			int n = _cands.Count;
			if (n == 0)
				return res;
			res.HadCandidates = true;
			int best = 0;
			for (int i = 1; i < n; i++)
				if (Beats(_cands[i], _cands[best]))
					best = i;
			Candidate w = _cands[best];
			res.Winner = w.Src;
			res.WinnerKnockback = w.Knockback;
			res.WinnerDamage = w.Damage;
			if (_inflight || blocked || statsBefore.Pending != 0)
			{
				Busy++;
				res.Busy = true;
				_cands.Clear();
				return res;
			}
			MtbIncomingHit hit = w.Hit;
			hit.ApplyFrame = frame;
			int rc = apply(ref hit);
			res.Rc = rc;
			res.Hit = hit;
			res.NextFrame = statsBefore.Frame;
			if (rc != 0)
			{
				QueueRefused++;
				_cands.Clear();
				return res;
			}
			Queued++;
			res.Queued = true;
			Spend(w.Src, frame);
			_inLosers.Clear();
			for (int i = 0; i < n; i++)
			{
				if (i == best)
					continue;
				Superseded++;
				res.Superseded++;
				// boss-hits-debuffs-team: a stream or a beam neither spends the tick's losers nor is spent by losing: a ball or the body that
				// lost to a flame is offered again next tick, never swallowed (the flame starts no recovery window); between the other
				// sources the rule stands.
				if (w.Src.Continuous || _cands[i].Src.Continuous)
					continue;
				Spend(_cands[i].Src, frame);
				_inLosers.Add(_cands[i].Src);
			}
			_inflight = true;
			_inSrc = w.Src;
			_inBefore = statsBefore;
			_inCounteredBefore = counteredBefore;
			_inAge = 0;
			_inFrame = frame;
			_inProtectionFrames = SharesWindow(w.Src) ? Math.Clamp(NpcHitInvulnerabilityFrames, 0, 600) : 0;
			_inContinuous = w.Src.Continuous;
			_cands.Clear();
			return res;
		}

		/// <summary>The offers of this tick are dropped, nothing is spent (the bridge does not own the player any more).</summary>
		public void DiscardCandidates() => _cands.Clear();

		/// <summary>
		/// After an engine step: what happened to the hit in flight, from the engine's counters (mtb_read_hit_stats): applied
		/// (it stays spent) or rejected (shield, intangibility, invincibility, a full log, expired: its source is given back,
		/// so the swing / projectile / spike window can hit again). Pending while the engine has not drained it yet.
		/// d2d-reflect: <paramref name="counteredNow"/> is the victim's MtbDeflectStats.Countered (v2.47; 0 without it): a shielded hit
		/// whose counter answered it is Countered -- spent like an applied hit, no recovery window (nothing was received).
		/// </summary>
		public Fate Resolve(in MtbHitStats now, uint frame = uint.MaxValue, uint counteredNow = 0)
		{
			if (!_inflight)
				return Fate.None;
			MtbHitStats b = _inBefore;
			Fate f;
			if (now.Queued < b.Queued || now.Applied < b.Applied) f = Fate.Lost;   // the engine was recreated: its counters restarted
			else if (now.Applied > b.Applied) f = Fate.Applied;
			else if (now.Shielded > b.Shielded)
				f = counteredNow > _inCounteredBefore ? Fate.Countered : now.ShieldRecorded > b.ShieldRecorded ? Fate.ShieldHit : Fate.Shielded;
			else if (now.Intangible > b.Intangible) f = Fate.Intangible;
			else if (now.Invincible > b.Invincible) f = Fate.Invincible;
			else if (now.LogFull > b.LogFull) f = Fate.LogFull;
			else if (now.Expired > b.Expired) f = Fate.Expired;
			else if (++_inAge >= MaxInflightSteps) f = Fate.TimedOut;
			else return Fate.Pending;
			_inflight = false;
			FateCount[(int)f]++;
			if (f == Fate.Applied && _inProtectionFrames > 0)
			{
				_protectedFrom = frame == uint.MaxValue ? unchecked(_inFrame + 1u) : frame;
				_protectionFrames = _inProtectionFrames;
			}
			if (f == Fate.ShieldHit)
			{
				_shieldFrom = frame == uint.MaxValue ? unchecked(_inFrame + 1u) : frame;   // native-v249 (row 18): the 2 s start
				_shieldFrames = ShieldWindowFrames;
			}
			if ((f == Fate.Applied || f == Fate.Countered) && _inContinuous)
			{
				_contFrom = frame == uint.MaxValue ? unchecked(_inFrame + 1u) : frame;   // boss-hits-debuffs-team: the streams' cadence starts
				_contFrames = ContinuousRehitFrames;
			}
			if (f != Fate.Applied && f != Fate.Countered && f != Fate.ShieldHit)
				GiveBack();
			_inLosers.Clear();
			return f;
		}

		/// <summary>The bridge lost the player (death, engine off) with a hit in flight: it never landed, give its source back.</summary>
		public void AbortInflight()
		{
			if (!_inflight)
				return;
			_inflight = false;
			FateCount[(int)Fate.Lost]++;
			GiveBack();
			_inLosers.Clear();
		}

		/// <summary>The winner did not land: it and the losers of its tick can hit again (D-coord-hit-arbiter (1)).</summary>
		private void GiveBack()
		{
			Unspend(_inSrc);
			foreach (HitSourceId l in _inLosers)
				Unspend(l);
			LosersReturned += _inLosers.Count;
		}
	}
}
