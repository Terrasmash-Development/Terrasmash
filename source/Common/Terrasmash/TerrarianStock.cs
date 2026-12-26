// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Terrasmash
{
	// The native stock match runs with EndHold. P1 never has a native body.
	public sealed class TerrarianStock : ModSystem
	{
		private static TerrarianStockRules _life;
		private static TerrasmashMatchPlan _plan;
		private static Vector2 _return, _spawn;
		private static int _hp, _mana, _lastHit, _self, _frame, _outFrame, _missing;
		private static readonly int[] Kills = new int[4], Previous = new int[4], PlayerKills = new int[4], LastStrike = new int[4];
		internal static void NotePlayerStrike(int slot)
		{
			if (Active && slot > 0 && slot < 4) LastStrike[slot] = _frame + 1;
		}
		private static Rectangle _blast;
		private static bool _saved;
		internal static int Hitting;
		internal static bool Active => _life != null;
		internal static bool Waiting => _life?.Waiting == true;

		internal static void BeforeMove()
		{
			if (_saved) return;
			var p = Main.LocalPlayer;
			_return = p.position;
			_hp = p.statLife;
			_mana = p.statMana;
			_saved = true;
		}

		internal static bool CanStart(TerrasmashMatchPlan plan, out string why)
		{
			bool arena = MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out _blast);
			bool rival = false;
			var slots = TerrarianStart.PartnerSlots(plan);
			for (int i = 1; i < 4; i++)
				if (slots[i] > 0 && (!plan.Teams || plan.TeamOf[i] != plan.TeamOf[0])) rival = true;
			why = TerrarianStockRules.Refusal(plan.Mode == TerrasmashMode.Stock && plan.TerrarianPvp && TerrarianStart.IsHost(plan),
				Main.netMode == NetmodeID.SinglePlayer, ExperimentalConfig.Instance?.TerrarianPvpEnabled == true,
				HitBridgeConfig.Instance?.EnableHitBridge == true, arena, rival);
			return why == null;
		}

		internal static void Start(TerrasmashMatchPlan plan)
		{
			BeforeMove();
			_plan = plan;
			_life = new TerrarianStockRules(plan.Stocks);
			_frame = _lastHit = _self = _missing = 0;
			_outFrame = -1;
			Array.Clear(Kills);
			Array.Clear(PlayerKills);
			Array.Clear(LastStrike);
			Array.Fill(Previous, _life.Stocks);
			var p = Main.LocalPlayer;
			_spawn = p.position;
			Respawn(p);
		}

		private static void Respawn(Player p)
		{
			p.RemoveAllGrapplingHooks();
			if (p.mount.Active) p.mount.Dismount(p);
			p.position = _spawn;
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16);
			p.statLife = p.statLifeMax2;
			p.immune = true;
			p.immuneTime = 90;
			p.GetModPlayer<TerrarianDuel>().ResetLife();
			_lastHit = 0;
		}

		internal static void NoteAttacker(int slot)
		{
			if (Active && slot > 0 && slot < 4) _lastHit = slot;
		}

		internal static bool PreventDeath(Player p)
		{
			if (p.whoAmI != Main.myPlayer || Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu) return false;
			if (Active) Lose(p);
			else
			{
				// Outside an arena only intercept a lethal blow from this bridge.
				if (!TerrarianDuel.Active || (Hitting <= 0 && !p.GetModPlayer<TerrarianDuel>().DamagingEffect) || !p.GetModPlayer<MeleePlayer>().TerrarianSelected) return false;
				p.GetModPlayer<TerrarianDuel>().ResetLife();
				p.statLife = p.statLifeMax2;
				p.immune = true;
				p.immuneTime = 120;
				Note("Terrarian KO");
			}
			return true;
		}

		/// <summary>KOs go to the log, not to the chat: the match line on screen shows his stocks and damage.</summary>
		private static void Note(string s) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrarian] " + s);

		private static void Lose(Player p)
		{
			p.statLife = p.statLifeMax2;
			p.immune = true;
			p.immuneTime = 90;
			if (!_life.Lose()) return;
			NoteAttacker(Hitting);
			if (_lastHit != 0) Kills[_lastHit]++;
			else _self++;
			if (_life.Stocks == 0) _outFrame = _frame;
			p.RemoveAllGrapplingHooks();
			p.velocity = Vector2.Zero;
			p.position = _spawn;
			p.itemAnimation = p.itemTime = 0;
			p.GetModPlayer<TerrarianDuel>().ResetLife();
			Note("P1 Terrarian: " + _life.Stocks + " stocks left");
		}

		public override void PostUpdateEverything()
		{
			if (!Active || ResultsSystem.Active || Main.gameMenu) return;
			var p = Main.LocalPlayer;
			if (_plan != TerrasmashSystem.Plan || !EngineDriver.CompanionsOnly || !MeleeModes.AnchorActive)
			{
				TerrasmashSystem.EndMatch("Terrarian match interrupted");
				if (Active) Finish();
				return;
			}
			if (CssMatchStart.TerrarianHeld || CssMatchStart.ScreenOpen) return;
			_frame++;
			if (Waiting)
			{
				p.immune = true;
				p.immuneTime = 90;
				p.position = _spawn;
				p.velocity = Vector2.Zero;
				if (_life.RespawnDue()) Respawn(p);
			}
			else if (!_blast.Contains(p.Center.ToPoint()) || p.statLife <= 0) Lose(p);
			int alive = _life.Stocks > 0 ? 1 : 0;
			for (int slot = 1; slot < 4; slot++)
			{
				if (_plan.Kinds[slot] == PortKind.Closed || _plan.CharKinds[slot] < 0) continue;
				if (MeleeModesNative.ReadSlotMatch(slot, out var m) < 0)
				{
					if (++_missing > 120) TerrasmashSystem.FinishMatch(p, "fighter stocks unavailable");
					return;
				}
				if (m.StocksLeft < Previous[slot])
				{
					if (LastStrike[slot] > 0 && _frame - LastStrike[slot] <= 300) PlayerKills[slot]++;
					LastStrike[slot] = 0;
				}
				Previous[slot] = m.StocksLeft;
				if (m.PlayerState != MeleeModesNative.StateEliminated && m.StocksLeft > 0) alive |= 1 << slot;
			}
			_missing = 0;
			if (TerrarianStockRules.Over(alive, _plan.Teams ? _plan.TeamOf : null))
				TerrasmashSystem.MatchOver(p, "GAME!", "Terrarian Stock");
		}

		internal static void FillResults(ResultPlayer[] players, int endFrame)
		{
			if (!Active) return;
			var r = players[0];
			r.Present = r.Human = true;
			r.CharKind = -1;
			r.Team = _plan.TeamOf[0];
			r.Stocks = _life.Stocks;
			r.Falls = _plan.Stocks - r.Stocks;
			r.SelfDestructs = _self;
			r.Percent = (int)Main.LocalPlayer.GetModPlayer<TerrarianDuel>().Percent;
			r.ElimFrame = _outFrame < 0 ? -1 : Math.Min(_outFrame, endFrame);
			for (int i = 1; i < 4; i++)
			{
				players[i].Kills[0] = Kills[i];
				r.Kills[i] = PlayerKills[i];
				// Do not convert a KO credited to another fighter into a second KO.
				int other = 0;
				for (int j = 1; j < 4; j++) other += players[j].Kills[i];
				r.Kills[i] = Math.Min(r.Kills[i], Math.Max(0, players[i].Falls - other));
				players[i].SelfDestructs = Math.Max(0, players[i].SelfDestructs - r.Kills[i]);
			}
		}

		private static void Restore()
		{
			if (!_saved) return;
			_saved = false;
			var p = Main.LocalPlayer;
			p.RemoveAllGrapplingHooks();
			if (p.mount.Active) p.mount.Dismount(p);
			p.position = _return;
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16);
			p.statLife = Math.Clamp(_hp, 1, p.statLifeMax2);
			p.statMana = Math.Clamp(_mana, 0, p.statManaMax2);
			p.immune = true;
			p.immuneTime = 90;
			p.GetModPlayer<TerrarianDuel>().ResetLife();
		}

		internal static void CancelStart()
		{
			Restore();
			MeleeModes.RemoveAnchor();
			FinalDestinationWorld.RemoveIfPlaced("Stock start failed");
		}

		internal static void Finish()
		{
			Hitting = 0; // oo10-finish
			if (!Active) return;
			_life = null;
			_plan = null;
			Restore();
			HitBridge.Reset();
			EngineDriver.ReleaseFighter();
			MeleeModes.ReleaseLocal();
		}

		public override void PreSaveAndQuit() => Finish();
		public override void OnWorldUnload() { _saved = false; _life = null; _plan = null; Hitting = 0; }

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (!Active || !CssMatchStart.HudVisible || ResultsSystem.Active) return;
			layers.Add(new LegacyGameInterfaceLayer("MeleeTerraria: Terrarian stocks", () =>
			{
				if (Active)
				{
					var duel = Main.LocalPlayer.GetModPlayer<TerrarianDuel>();
					Utils.DrawBorderString(Main.spriteBatch, $"P1 Terrarian    x{_life.Stocks}    {duel.Percent:0}%",
						new Vector2(24, Main.screenHeight / Main.UIScale - 100), Color.Gold);
				}
				return true;
			}, InterfaceScaleType.UI));
		}
	}
}
