// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Terraria's hazards on the CPU dummies (agent:bridge-dummies; docs/HIT_BRIDGE.md, "Puente para los munecos de CPU").
	/// A dummy is an engine fighter in slot 1..3 with no Terraria Player, so Terraria never calls Player.Hurt for it: once a
	/// tick (HitBridge.FlushTick, after the players, the enemies and the projectiles moved) this looks for what Terraria
	/// would have hurt a player with, against the dummy's Melee body (DummyBody: its hurt capsules with MTB v2.22, a
	/// Terraria-player-sized box on its feet otherwise), and offers each hit to that dummy's own arbiter
	/// (HitBridge.OfferTo, VictimSlot = the slot), with the local fighter's rules:
	///  - an enemy's contact (Player.Update_NPCCollision's filter: active, not friendly, damage &gt; 0; its melee rectangle from
	///    NPC.GetMeleeCollisionData; the damage Main.DamageVar(damage x multiplier)) only inside the Active phase of its own
	///    swing against that dummy (DummySwing = NpcSwing's numbers), one hit per swing;
	///  - a hostile projectile (Projectile.Damage's hostile branch: Colliding against the body's box, damage
	///    Main.DamageVar(damage) x 2), one hit per instance and penetration count;
	///    boss-hits-debuffs-team: with Terraria's own damage hitbox (<see cref="DamageHitbox"/>), at each of the tick's steps
	///    (<see cref="Touches"/>), and only when the projectile's mods let it hurt that fighter (CanHitPlayer, <see cref="HookPlayer"/>);
	///    a stream or a beam hitting a human follows HitTickBrain.ContinuousRehitFrames;
	///  - a tile that hurts on touch (Collision.HurtTiles with no player, TileID.Sets.TouchDamageImmediate), one per spike window;
	///  - lava without the MTB v2.16 device (otherwise HitBridgeLava's rectangles cover every live slot): Brinstar's acid values,
	///    one per 30 frames.
	/// Nothing here changes an enemy's AI, gives Terraria a player, or touches a dummy that is dead or asleep past a blast zone.
	/// The reverse direction (a dummy's own Melee hitboxes striking enemies) is HitBridge.AfterEngineStep's, for slots 1..3.
	///
	/// R29 (InteractionPolicy, task g4-cpu-npc-isolation): the enemy's swing and contact, and the projectiles, are for the local
	/// HUMANS of slots 1..3 only. A CPU dummy passes through enemies and their projectiles; the tiles, the lava and the
	/// environment's projectiles (traps) still hurt it.
	///
	/// nana-hits: the Ice Climbers' second fighter is a body of her own here, for every slot, P1's included (Terraria's Player only stands
	/// for Popo). The arrays go by <see cref="HitVictimSet"/>'s victim index: 1..3 the main fighters of P2-P4, 4..7 the Nanas of slots 0..3. An
	/// enemy or a projectile that touches both hits each once, as one Melee hitbox does; the slot's role and permissions are hers too.
	/// She has a body only with a DLL that takes the hit (<see cref="HitBridgeVictimNative.HasPartnerHits"/>), and never while she is out
	/// (dead, asleep, on the rebirth platform) or held by a fighter.
	/// </summary>
	public static partial class HitBridgeDummies
	{
		// Compile-time proof that DummySwing's numbers are NpcSwing's (CS0020 if one differs).
		private const int AssertStartup = 1 / (DummySwing.StartupFrames == NpcSwing.StartupFrames ? 1 : 0);
		private const int AssertActive = 1 / (DummySwing.ActiveFrames == NpcSwing.ActiveFrames ? 1 : 0);
		private const int AssertRecovery = 1 / (DummySwing.RecoveryFrames == NpcSwing.RecoveryFrames ? 1 : 0);
		private const int AssertMargin = 1 / (DummySwing.EngageMargin == NpcSwing.EngageMargin ? 1 : 0);

		private static readonly DummySwing _swing = new(Main.maxNPCs + 1);
		private static readonly DummyBody[] _bodies = NewBodies();
		private static readonly MtbHurtbox[] _hurt = new MtbHurtbox[DummyBody.MaxCapsules];
		private static readonly MtbHurtbox[] _hurtPartner = new MtbHurtbox[DummyBody.MaxCapsules];
		private static uint _bodiesFrame = uint.MaxValue;
		private static int _bodiesSpawns = -1;
		private static EngineSession _bodiesSession;

		/// <summary>Offers made to the dummies, by kind (log and lab).</summary>
		public static int ContactOffers, ProjectileOffers, TileOffers, LavaOffers;

		private static DummyBody[] NewBodies()
		{
			var bodies = new DummyBody[HitVictimSet.Victims];
			for (int v = 0; v < bodies.Length; v++)
				bodies[v] = new DummyBody();
			return bodies;
		}

		/// <summary>The body of victim index 1..7 as last refreshed (null for 0, the local fighter: Terraria's Player).</summary>
		public static DummyBody Body(int victim) => victim > 0 && victim < _bodies.Length ? _bodies[victim] : null;

		public static void Reset()
		{
			_swing.ResetAll();
			foreach (DummyBody b in _bodies)
				b.Clear();
			_bodiesFrame = uint.MaxValue;
			_bodiesSpawns = -1;
			_bodiesSession = null;
			ContactOffers = ProjectileOffers = TileOffers = LavaOffers = 0;
		}

		/// <summary>The dummies' bodies after the engine's last step (refreshed once per engine frame).</summary>
		private static int RefreshBodies(EngineSession s)
		{
			if (s?.Mesh == null)
			{
				foreach (DummyBody b in _bodies)
					b.Clear();
				return 0;
			}
			if (_bodiesFrame == s.State.Frame && _bodiesSpawns == s.Spawns && ReferenceEquals(_bodiesSession, s))
				return CountLive();   // the same engine frame of the same creation: PostUpdateNpcs and FlushTick share one read
			_bodiesFrame = s.State.Frame;
			_bodiesSpawns = s.Spawns;
			_bodiesSession = s;
			for (int slot = 1; slot < HitVictimSet.Slots; slot++)
			{
				DummyBody b = _bodies[slot];
				// agent:fable-p2: the local humans of slots 1..3 (IsPlanned) take Terraria's hazards like the dummies.
				if (!s.IsPlanned(slot) || DummyBody.Bodyless(in s.OtherStates[slot]))
				{
					b.Clear();
					continue;
				}
				int n = HitBridgeVictimNative.HasHurtboxes ? HitBridgeVictimNative.ReadHurtboxes(slot, _hurt) : 0;
				b.Set(slot, in s.OtherStates[slot], s.Mesh.OriginPxX, s.Mesh.OriginPxY, _hurt, Math.Max(0, n));
			}
			RefreshPartners(s);
			return CountLive();
		}

		/// <summary>nana-hits: the Nana of every Ice Climbers slot that Terraria's hazards reach, by her own state and hurt capsules.</summary>
		private static void RefreshPartners(EngineSession s)
		{
			bool can = HitBridgeVictimNative.HasPartnerHits;
			for (int slot = 0; slot < HitVictimSet.Slots; slot++)
			{
				DummyBody b = _bodies[HitVictimSet.PartnerOf(slot)];
				bool climbers = can && (slot == 0 ? s.HasFighter && !s.LocalDetached && s.State.FighterKind == NativeNana.FighterKindPopo
					: s.IsPlanned(slot) && s.OtherStates[slot].FighterKind == NativeNana.FighterKindPopo);
				if (!climbers || NativeNana.ReadStateSub(slot, NativeNana.SubPartner, out MtbFighterState st) != 0 || DummyBody.Bodyless(in st) || PartnerHeld(slot))
				{
					b.Clear();
					continue;
				}
				int n = HitBridgeVictimNative.ReadPartnerHurtboxes(slot, _hurtPartner);
				b.Set(slot, in st, s.Mesh.OriginPxX, s.Mesh.OriginPxY, _hurtPartner, Math.Max(0, n));
			}
		}

		/// <summary>A fighter holds her (a grab, a swallow). Without the read the engine still drops the hit in its own step.</summary>
		private static bool PartnerHeld(int slot)
			=> GrabSeamNative.ReadGrabSub(slot, NativeNana.SubPartner, out MtbGrabState g) >= 0 && g.Held != 0;

		private static int CountLive()
		{
			int n = 0;
			for (int v = 1; v < _bodies.Length; v++)
				n += _bodies[v].Live ? 1 : 0;
			return n;
		}

		private static Rectangle BoxRect(DummyBody b)
		{
			b.BoxInt(out int x, out int y, out int w, out int h);
			return new Rectangle(x, y, w, h);
		}

		/// <summary>
		/// boss-hits-debuffs-team: Projectile.Damage_GetHitbox (private in tModLoader; decompiled from the installed tModLoader.dll), the box
		/// Terraria tests a hostile projectile with against the local player, so P2-P4 are tested with the same one: EyeFire (the Twins'
		/// flamethrower, a 6x6 body inside its flames) +30 on each side, Flames by its age, FlamesTrap +20, aiStyle 29 +4,
		/// HoundiusShootiusFireball +10, then the mods' ModifyDamageHitbox. HitBridge.OnHurtAttempt uses it too (the stream / beam test).
		/// </summary>
		internal static Rectangle DamageHitbox(Projectile proj)
		{
			var hitbox = new Rectangle((int)proj.position.X, (int)proj.position.Y, proj.width, proj.height);
			if (proj.type == ProjectileID.EyeFire)
				hitbox.Inflate(30, 30);
			if (proj.type == ProjectileID.Flames)
			{
				int n = (int)Utils.Remap(proj.localAI[0], 0f, 72f, 10f, 40f);
				hitbox.Inflate(n, n);
			}
			if (proj.type == ProjectileID.FlamesTrap)
				hitbox.Inflate(20, 20);
			if (proj.aiStyle == 29)
				hitbox.Inflate(4, 4);
			if (proj.type == ProjectileID.HoundiusShootiusFireball)
				hitbox.Inflate(10, 10);
			ProjectileLoader.ModifyDamageHitbox(proj, ref hitbox);
			return hitbox;
		}

		/// <summary>The most steps of one tick sampled by <see cref="Touches"/> (a hitscan with dozens of extra updates: its last 16).</summary>
		private const int MaxSweepSteps = 16;

		/// <summary>
		/// boss-hits-debuffs-team: did the projectile's damage reach the body during this tick? Terraria tests it at each of its
		/// extraUpdates + 1 steps of a tick (Projectile.Damage runs in every update); here it is seen once, at its last position, so when the
		/// tick's path passes near the body the earlier steps are sampled back along its velocity, each with its own box. <paramref name="outside"/>:
		/// it reached the body only beyond every step's box. That is not yet a beam: old positions (DD2BetsyFireball) and a swept
		/// box do the same. <see cref="ModLineHit"/> is what a mod beam still has to pass.
		/// </summary>
		private static bool Touches(Projectile proj, Rectangle hb, Rectangle box, out bool outside)
		{
			Vector2 v = float.IsFinite(proj.velocity.X) && float.IsFinite(proj.velocity.Y) ? proj.velocity : Vector2.Zero;
			int steps = v == Vector2.Zero ? 0 : Math.Clamp(proj.extraUpdates, 0, MaxSweepSteps);
			if (steps > 0 && !Rectangle.Union(hb, Back(hb, v, steps)).Intersects(box))
				steps = 0;   // the tick's whole path is far from the body: its last position says it all
			bool hit = false, inBox = false;
			for (int k = 0; k <= steps && !inBox; k++)
			{
				Rectangle r = k == 0 ? hb : Back(hb, v, k);
				if (!proj.Colliding(r, box))
					continue;
				hit = true;
				inBox = r.Intersects(box);
			}
			outside = hit && !inBox;
			return hit;
		}

		private static Rectangle Back(Rectangle r, Vector2 v, int k)
		{
			r.Offset(-(int)Math.Round(v.X * k), -(int)Math.Round(v.Y * k));
			return r;
		}

		private static Player _standIn;

		/// <summary>
		/// boss-hits-debuffs-team: the Terraria player a mod's CanHit hook is asked about for the fighter of slot 1..3.
		/// When <see cref="LocalParticipantRegistry.IdentityForSlot"/> has published this slot, that object is already
		/// <c>Main.player[whoAmI]</c>. It is pinned onto <paramref name="box"/> (position, size, active, not dead) so a hook that reads the
		/// argument and a hook that reads <c>Main.player[whoAmI]</c> see the same fighter, not a blank <see cref="Player"/>.
		/// With no identity (the registry is off unless ExperimentalExtraFighterTargeting is on, or the slot is a CPU) there is no host
		/// slot to install. The private stand-in is used then. Its whoAmI comes from <see cref="HitBridgeLogic.StandInWhoAmI"/>: a valid
		/// <c>Main.player</c> index that is not <see cref="Main.myPlayer"/>, so a hook that writes <c>Main.player[whoAmI]</c> cannot touch P1.
		/// The argument is still this stand-in, not <see cref="Main.LocalPlayer"/>. The hit is not dropped: IdentityForSlot is
		/// null for every slot 1..3 while the registry is off, and P2-P4 would otherwise take no projectile and no contact.
		/// Position, size, whoAmI, active and dead are set on every call. The stand-in also gets a living life and no i-frames, so a reused
		/// object cannot still say it is dead or immune from an earlier hook.
		/// <see cref="ArmForHooks"/> runs on this object and on a published identity before the caller asks CanHit:
		/// <c>PlayerLoader.SetupPlayer</c> once while <c>modPlayers</c> is empty, then <see cref="MeleePlayer.MeleeModeActive"/> forced
		/// false so <see cref="MeleePlayer.CanBeHitByNPC"/> lets the hit through.
		/// </summary>
		private static Player HookPlayer(int victim, Rectangle box)
		{
			// nana-hits: a published identity (and P1's own Player) is the main fighter's; Nana always asks through the stand-in.
			Player published = HitVictimSet.IsPartner(victim) ? null : LocalParticipantRegistry.IdentityForSlot(victim);
			if (published != null && (uint)published.whoAmI < (uint)Main.maxPlayers && ReferenceEquals(Main.player[published.whoAmI], published))
			{
				PinFighter(published, box);
				ArmForHooks(published);
				return published;
			}
			Player p = _standIn ??= new Player();
			int length = Main.player == null ? 0 : Main.player.Length;
			int who = HitBridgeLogic.StandInWhoAmI(Main.myPlayer, Main.maxPlayers, length);
			if ((uint)who < (uint)length)
				p.whoAmI = who;
			PinFighter(p, box);
			p.velocity = Vector2.Zero;
			p.ghost = false;
			p.immune = false;
			p.immuneTime = 0;
			if (p.statLifeMax < 1)
				p.statLifeMax = 1;
			if (p.statLifeMax2 < 1)
				p.statLifeMax2 = p.statLifeMax;
			if (p.statLife < 1)
				p.statLife = p.statLifeMax2;
			ArmForHooks(p);
			return p;
		}

		private static Action<Player> _setupPlayer;
		private static FieldInfo _modPlayersField;
		private static bool _setupBound;

		/// <summary>
		/// g16c: <c>new Player()</c> leaves <c>modPlayers</c> empty. <c>PlayerLoader.CanBeHitByNPC</c> and
		/// <c>CanBeHitByProjectile</c> then index that array with the hook list and throw, and <c>FlushTick</c> drops the tick.
		/// <c>PlayerLoader.SetupPlayer(Player)</c> has no entry in tModLoader.xml, so it is resolved by name, the same way
		/// <c>PlayerIO</c> is. Called while <c>modPlayers</c> is empty, and never on the real local player.
		/// <see cref="MeleePlayer.MeleeModeActive"/> stays false: the override returns true then, and the stand-in must not borrow P1's swing gate.
		/// </summary>
		internal static void ArmForHooks(Player player)
		{
			if (player == null)
				return;
			if (Main.player != null && (uint)Main.myPlayer < (uint)Main.player.Length && ReferenceEquals(player, Main.player[Main.myPlayer]))
				return;
			BindSetup();
			if (_setupPlayer != null && ModPlayersEmpty(player))
				_setupPlayer(player);
			if (!ModPlayersEmpty(player) && player.TryGetModPlayer(out MeleePlayer melee))
				melee.MeleeModeActive = false;
		}

		private static void BindSetup()
		{
			if (_setupBound)
				return;
			_setupBound = true;
			_modPlayersField = typeof(Player).GetField("modPlayers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			MethodInfo method = typeof(PlayerLoader).GetMethod("SetupPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Player) }, null);
			if (method != null)
				_setupPlayer = (Action<Player>)Delegate.CreateDelegate(typeof(Action<Player>), method);
		}

		private static bool ModPlayersEmpty(Player player)
		{
			BindSetup();
			if (_modPlayersField == null)
				return true;
			return _modPlayersField.GetValue(player) is not Array mods || mods.Length == 0;
		}

		/// <summary>The body a CanHit hook reads: where the hit was tested, alive, and not dead.</summary>
		private static void PinFighter(Player p, Rectangle box)
		{
			p.position = new Vector2(box.X, box.Y);
			p.width = Math.Max(1, box.Width);
			p.height = Math.Max(1, box.Height);
			p.active = true;
			p.dead = false;
		}

		/// <summary>
		/// A mod projectile's hit is a line (the mod equivalent of PhantasmalDeathray / DD2BetsyFlameBreath), not a ball, when the body
		/// rectangles missed, the recent positions do not contain the fighter (vanilla's old-position loop for types 466, 580 and 686 stops
		/// at the first 0,0 sample), and the fighter is forward of the projectile along its velocity or its rotation, outside a box grown by
		/// the projectile's own size. Vanilla types are never this: <see cref="HitBridgeLogic.IsVanillaBeam"/> lists those beams.
		/// <paramref name="bodyMissed"/> is Touches' "outside" flag, or P1's damage box missing the player.
		/// </summary>
		internal static bool ModLineHit(Projectile proj, Rectangle damageBox, Rectangle target, bool bodyMissed)
		{
			if (proj == null || proj.type < ProjectileID.Count || !bodyMissed)
				return false;
			if (OldPosHits(damageBox, proj.oldPos, target))
				return false;
			int pad = Math.Max(proj.width, proj.height);
			if (pad < 0)
				return false;
			Rectangle near = damageBox;
			near.Inflate(pad, pad);
			if (near.Intersects(target))
				return false;
			Point center = target.Center;
			Vector2 to = new Vector2(center.X, center.Y) - proj.Center;
			return Along(proj.velocity, to, target) || Along(RotationVector(proj.rotation), to, target);
		}

		private static bool OldPosHits(Rectangle box, Vector2[] old, Rectangle target)
		{
			if (old == null)
				return false;
			for (int n = 0; n < old.Length && (old[n].X != 0f || old[n].Y != 0f); n++)
			{
				if (!float.IsFinite(old[n].X) || !float.IsFinite(old[n].Y))
					continue;
				box.X = (int)old[n].X;
				box.Y = (int)old[n].Y;
				if (box.Intersects(target))
					return true;
			}
			return false;
		}

		private static Vector2 RotationVector(float rotation)
			=> float.IsFinite(rotation) ? new Vector2((float)Math.Cos(rotation), (float)Math.Sin(rotation)) : Vector2.Zero;

		/// <summary>True when <paramref name="to"/> lies in front of <paramref name="dir"/> and within the fighter's size of that axis.</summary>
		private static bool Along(Vector2 dir, Vector2 to, Rectangle target)
		{
			if (!float.IsFinite(dir.X) || !float.IsFinite(dir.Y) || !float.IsFinite(to.X) || !float.IsFinite(to.Y))
				return false;
			float len2 = dir.X * dir.X + dir.Y * dir.Y;
			if (!(len2 > 0.0001f))
				return false;
			float len = (float)Math.Sqrt(len2);
			float along = (dir.X * to.X + dir.Y * to.Y) / len;
			if (!(along > 0f))
				return false;
			float cross = Math.Abs(dir.X * to.Y - dir.Y * to.X) / len;
			float beam = Math.Max(target.Width, target.Height);
			return cross <= beam;
		}

		/// <summary>NpcSwingSystem's filter: an enemy that may swing at all. One in any fighter's hold (the engine's grab, swallowed) or buried
		/// hurts nobody: MeleePlayer.CanBeHitByNPC says so for P1's main fighter only, and it is held right beside Nana.</summary>
		private static bool MaySwing(NPC npc, MeleePlayer mp)
			=> npc.active && !npc.friendly && npc.damage > 0 && mp.Grab.Target != npc.whoAmI
			&& !NpcGrab.IsHeld(npc.whoAmI) && !NpcBury.IsBuried(npc.whoAmI);

		/// <summary>From HitBridge.PostUpdateNpcs: one frame of every enemy's swing against every dummy; a swing out of its Active
		/// phase may hit that dummy again next time.</summary>
		public static void PostUpdateNpcs(Player p)
		{
			EngineSession s = EngineDriver.Session;
			if ((!HitBridge.Owns(p) && !HitBridge.OwnsCompanions(p)) || RefreshBodies(s) == 0)
			{
				_swing.ResetAll();
				return;
			}
			var mp = p.GetModPlayer<MeleePlayer>();
			HitVictimSet victims = HitBridge.Victims;
			// R29: an enemy winds up at a CPU only when this session captured combat. A closed session, and the lab rival, get no contact.
			Span<bool> meets = stackalloc bool[_bodies.Length];
			for (int v = 1; v < _bodies.Length; v++)
				meets[v] = (!HitVictimSet.IsPartner(v) || _bodies[v].Live) && InteractionPolicyHost.MeetsNpcs(s, HitVictimSet.SlotOf(v), InteractionPolicy.Operation.Contact);
			// R20: a human fighter (P2-P4) is hurt by a dashing boss at once, like the local fighter. An authorized CPU gets that charge too.
			bool fast = HitBridgeConfig.Instance?.FastEnemiesHurtOnContact == true;
			if (fast)
				NpcMotion.Update();
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC npc = Main.npc[i];
				bool may = MaySwing(npc, mp);
				for (int v = 1; v < _bodies.Length; v++)
				{
					if (!meets[v])
					{
						_swing.Reset(i, v);
						victims.Brains[v].ClearNpcSpent(i);
						continue;
					}
					DummyBody b = _bodies[v];
					bool body = InteractionPolicyHost.NpcBody(s, HitVictimSet.SlotOf(v));
					bool inRange = may && body && b.Live && DummySwing.InRange(npc.position.X, npc.position.Y, npc.width, npc.height, b.BoxX, b.BoxY, b.BoxW, b.BoxH);
					// NpcSwing.Step: an enemy that takes no damage does not START a swing (one already started goes on)
					if (inRange && npc.dontTakeDamage && _swing.PhaseOf(i, v) == DummySwing.Phase.Idle)
						inRange = false;
					bool charging = false;
					if (fast && inRange && body && NpcMotion.TryStep(npc, out Vector2 step))
					{
						charging = FastContact.Charges(step.X, step.Y, npc.position.X, npc.position.Y, npc.width, npc.height,
							b.BoxX, b.BoxY, b.BoxW, b.BoxH)
							&& IncomingHitReactions.BossOrMiniboss(npc);
					}
					// Same instant rule as NpcSwing.Step: a contact shot does not wind up (P2-P4 share SwingRule.Advance).
					_swing.Step(i, v, may && body && b.Live, inRange, charging, DeflectPolicy.ContactShot(DeflectFacts.IsProjectileNpc(npc), npc.type));
					if (_swing.PhaseOf(i, v) != DummySwing.Phase.Active)
						victims.Brains[v].ClearNpcSpent(i);
				}
			}
		}

		/// <summary>From HitBridge.FlushTick (the bridge owns the local fighter): this tick's hazards on every live dummy.</summary>
		public static void OfferTick(Player p, EngineSession s)
		{
			if (RefreshBodies(s) == 0)
				return;
			var cfg = HitBridgeConfig.Instance;
			uint frame = s.State.Frame;   // the next step's index, as for the local fighter
			for (int v = 1; v < _bodies.Length; v++)
			{
				DummyBody b = _bodies[v];
				if (!b.Live)
					continue;
				Rectangle box = BoxRect(b);
				if (NpcContactOpen(s, HitVictimSet.SlotOf(v)))
					OfferContacts(v, b, box, s, frame, cfg);   // R29: a CPU passes through enemies unless this session captured combat
				OfferProjectiles(v, b, box, s, frame, cfg);
				OfferTiles(v, b, box, s, frame, cfg);
				OfferLavaFallback(v, b, box, s, frame, cfg);
			}
		}

		private static HitBridgeLogic.HitRequest Request(EngineSession s, int slot, uint frame, HitBridgeConfig cfg, int damage, int kind, uint flags,
		                                                 int index, uint gen, int hitDirection, Vector2 src, Vector2 vel, DummyBody b)
			=> new HitBridgeLogic.HitRequest
			{
				ApplyFrame = frame,
				Percent = cfg.Percent(damage, balanceEnemyHit: HumanBalance.Pve(s, slot, InteractionPolicyHost.CpuBalance(s, slot)) && (kind == HitBridgeLogic.KindNpc || kind == HitBridgeLogic.KindProjectile)),
				Angle = cfg.IncomingAngle,
				Growth = cfg.IncomingKnockbackGrowth,
				BaseKb = cfg.IncomingBaseKnockback,
				Kind = kind,
				Flags = flags,
				Index = index,
				Gen = gen,
				HitDirection = hitDirection,
				OriginPxX = s.Mesh.OriginPxX,
				OriginPxY = s.Mesh.OriginPxY,
				SrcPxX = src.X,
				SrcPxY = src.Y,
				VelPxX = vel.X,
				VelPxY = vel.Y,
				FighterCenterPxX = b.FeetX,
			};

		private static void OfferContacts(int victim, DummyBody b, Rectangle box, EngineSession s, uint frame, HitBridgeConfig cfg)
		{
			int slot = HitVictimSet.SlotOf(victim);
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				if (_swing.PhaseOf(i, victim) != DummySwing.Phase.Active)
					continue;
				NPC npc = Main.npc[i];
				if (!npc.active || npc.friendly || npc.damage <= 0)
					continue;
				int specialHit = -1;
				float mult = 1f;
				Rectangle npcRect = npc.getRect();
				NPC.GetMeleeCollisionData(box, i, ref specialHit, ref mult, ref npcRect);
				if (!b.Touches(npcRect.X, npcRect.Y, npcRect.Width, npcRect.Height))
					continue;
				// boss-hits-debuffs-team: the same two hooks P1 gets (CombinedHooks.CanNPCHitPlayer). Ceaseless Void still hurts only within 50 px.
				Player hook = HookPlayer(victim, box);
				if (!NPCLoader.CanHitPlayer(npc, hook, ref specialHit) || !PlayerLoader.CanBeHitByNPC(hook, npc, ref specialHit))
					continue;
				int damage = Main.DamageVar(npc.damage * mult, 0f);
				if (damage <= 0)
					continue;
				// Update_NPCCollision: -1 when the enemy's centre is right of the player's, +1 otherwise
				int dir = npc.position.X + npc.width / 2 < b.FeetX ? 1 : -1;
				HitBridgeLogic.HitRequest req = Request(s, slot, frame, cfg, damage, HitBridgeLogic.KindNpc, HitBridgeNative.HiContact, i, ElementalNpcIdentity.GetSerial(npc),
					dir, npc.Center, npc.velocity, b);
				bool human = HumanBalance.Pve(s, slot, InteractionPolicyHost.CpuBalance(s, slot));
				bool shot = DeflectPolicy.ContactShot(DeflectFacts.IsProjectileNpc(npc), npc.type);
				HitBridgeLogic.ApplyReaction(ref req, shot
					? IncomingHitReactions.ForContactShot(npc.width, npc.height, npc.scale, cfg, human)
					: IncomingHitReactions.ForNpc(npc, cfg, human));
				if (HitBridge.OfferTo(victim, HitSourceId.Npc(i), req, HitBridge.TerrariaDefaultKnockback, damage,
					Math.Max(1, cfg.SpikeWindowFrames), cfg))
					ContactOffers++;
			}
		}

		private static void OfferProjectiles(int victim, DummyBody b, Rectangle box, EngineSession s, uint frame, HitBridgeConfig cfg)
		{
			for (int i = 0; i < Main.maxProjectiles; i++)
				OfferProjectile(victim, b, box, s, frame, cfg, i);
		}

		/// <summary>One hostile projectile against one live body: the tick's sampling (<see cref="OfferProjectiles"/>) and a dying one (<see cref="OfferDying"/>).</summary>
		private static void OfferProjectile(int victim, DummyBody b, Rectangle box, EngineSession s, uint frame, HitBridgeConfig cfg, int i)
		{
			int slot = HitVictimSet.SlotOf(victim);
			Projectile proj = Main.projectile[i];
			if (!proj.active || !proj.hostile || proj.damage <= 0)
				return;
			// R29/D12, before any collision test: a CPU meets the environment's projectiles, and an enemy's when this session
			// captured combat. A Terrarian's or an untraced one (logged once per type) still passes through. A human meets them all.
			if (!InteractionPolicyHost.ProjectileMeets(s, slot, proj))
				return;
			// boss-hits-debuffs-team: Terraria's own damage hitbox (the Twins' fire is 66x66, not its 6x6 body), at every step of the tick
			Rectangle hb = DamageHitbox(proj);
			if (!Touches(proj, hb, box, out bool outside))
				return;
			// The same two hooks P1 gets (CombinedHooks.CanBeHitByProjectile). IceBomb still cannot hurt before 120 frames.
			Player hook = HookPlayer(victim, box);
			if (!ProjectileLoader.CanHitPlayer(proj, hook) || !PlayerLoader.CanBeHitByProjectile(hook, proj))
				return;
			int damage = Main.DamageVar(proj.damage, 0f) * 2;   // Projectile.Damage: hostile damage x 2 against a player
			if (damage <= 0)
				return;
			// Projectile.Damage: -1 when the player's centre is left of the projectile's, +1 otherwise
			int dir = b.FeetX < proj.position.X + proj.width / 2 ? -1 : 1;
			uint serial = proj.GetGlobalProjectile<HitBridgeProjectile>().Serial;
			HitBridgeLogic.HitRequest req = Request(s, slot, frame, cfg, damage, HitBridgeLogic.KindProjectile, HitBridgeNative.HiProjectile, i, serial, dir,
													proj.Center, proj.velocity, b);
			HitBridgeLogic.ApplyReaction(ref req, IncomingHitReactions.ForProjectile(proj, damage, cfg, human: HumanBalance.Pve(s, slot, InteractionPolicyHost.CpuBalance(s, slot))));
			DeerclopsIceLaunch.Stamp(proj.type, ref req);
			bool lineHit = ModLineHit(proj, hb, box, outside);
			bool continuous = Stream(s, slot, proj.penetrate, proj.aiStyle, proj.type, lineHit);   // R29: never for a CPU unless this session allows it
			if (HitBridge.OfferTo(victim, HitSourceId.Projectile(i, serial, proj.penetrate, continuous), req,
								  HitBridge.TerrariaDefaultKnockback, damage, Math.Max(1, cfg.SpikeWindowFrames), cfg))
				ProjectileOffers++;
		}

		/// <summary>
		/// traps-switches (design section 6, "Limites actuales"): a hostile projectile killed during the tick (a dart that reaches a wall, a
		/// boulder that breaks, an explosion that ends) is gone before <see cref="OfferTick"/> samples the projectiles, so a body it crossed this
		/// tick was never offered it. HitBridgeProjectile.OnKill offers it here, while it is still active, to every live body with the same
		/// identity (whoAmI, serial, penetrate) and the same arbiter: one that was already offered it is spent, nothing is offered twice.
		/// </summary>
		public static void OfferDying(Projectile proj)
		{
			if (proj == null || !proj.active || !proj.hostile || proj.damage <= 0 || proj.whoAmI < 0 || proj.whoAmI >= Main.maxProjectiles)
				return;
			Player p = Main.LocalPlayer;
			EngineSession s = EngineDriver.Session;
			if (s?.Mesh == null || !(HitBridge.Owns(p) || HitBridge.OwnsCompanions(p)) || RefreshBodies(s) == 0)
				return;
			var cfg = HitBridgeConfig.Instance;
			uint frame = s.State.Frame;
			for (int v = 1; v < _bodies.Length; v++)
			{
				DummyBody b = _bodies[v];
				if (b.Live)
					OfferProjectile(v, b, BoxRect(b), s, frame, cfg, proj.whoAmI);
			}
		}

		private static void OfferTiles(int victim, DummyBody b, Rectangle box, EngineSession s, uint frame, HitBridgeConfig cfg)
		{
			int slot = HitVictimSet.SlotOf(victim);
			Collision.HurtTile t = Collision.HurtTiles(new Vector2(box.X, box.Y), box.Width, box.Height, null);
			if (t.type < 0 || t.type >= TileID.Sets.TouchDamageImmediate.Length)
				return;
			int raw = TileID.Sets.TouchDamageImmediate[t.type];
			if (raw <= 0)
				return;   // hot / suffocating / bleeding tiles only give Terraria debuffs, which a fighter never has
			int damage = Main.DamageVar(raw, 0f);
			if (damage <= 0)
				return;
			if (HitBridge.OfferTo(victim, HitSourceId.Tiles(), Request(s, slot, frame, cfg, damage, HitBridgeLogic.KindEnvironment, HitBridgeNative.HiEnvironment,
			                                                         -1, 0, 0, new Vector2(b.FeetX, b.FeetY + 8f), Vector2.Zero, b),
			                      HitBridge.TerrariaDefaultKnockback, damage, Math.Max(1, cfg.SpikeWindowFrames), cfg))
				TileOffers++;
		}

		private static void OfferLavaFallback(int victim, DummyBody b, Rectangle box, EngineSession s, uint frame, HitBridgeConfig cfg)
		{
			int slot = HitVictimSet.SlotOf(victim);
			if (!cfg.LavaAsHit || HitBridgeLava.Native)
				return;   // with the v2.16 device the engine applies the acid itself, from HitBridgeLava's rectangles around every slot
			if (!Collision.LavaCollision(new Vector2(box.X, box.Y), box.Width, box.Height))
				return;
			HitBridgeLogic.HitRequest req = Request(s, slot, frame, cfg, 1, HitBridgeLogic.KindEnvironment, HitBridgeNative.HiEnvironment, -1, 0, 0,
			                                        new Vector2(b.FeetX, b.FeetY), Vector2.Zero, b);
			req.Percent = BrinstarAcid.Damage;
			req.Angle = BrinstarAcid.KbAngle;
			req.Growth = (int)BrinstarAcid.KbGrowth;
			req.BaseKb = (int)BrinstarAcid.BaseKb;
			req.Element = BrinstarAcid.Element;
			if (HitBridge.OfferTo(victim, HitSourceId.Lava(), req, HitBridge.TerrariaDefaultKnockback, 1, BrinstarAcid.RehitFrames, cfg))
				LavaOffers++;
		}
	}
}
