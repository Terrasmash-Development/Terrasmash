// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// LAB ONLY. The fire-test scenarios of docs/LAB_FIRE_TESTS.md: a JSON file (scenarios/sNN_*.json, written by
	/// tools/make_scenarios.py) holds the beats LabScript plays AND the "ops" that act on the world at a given frame of a beat
	/// (break a block, stamp terrain, spawn an enemy, inject a hit, place the arena anchor, switch fighter...). While it plays,
	/// this class also writes melee_fire.jsonl next to melee_trace.jsonl: one probe row per beat frame and an event per op, so
	/// tools/analyze_fire.py can say PASA / FALLA / NO CONCLUYENTE without anyone looking at the screen.
	///
	/// Nothing here runs unless MELEE_LAB=1, MELEE_SCRIPT=1 and MELEE_SCENARIO=&lt;path to the JSON&gt;. Without MELEE_SCENARIO
	/// every method returns at its first line and LabScript behaves exactly as before (beats from LabBeats, immune player,
	/// hostiles cleared), so the oracle runs of tools/run_compare.sh are unchanged.
	///
	/// It only drives what a player could do (mine a tile, place a tile, be hit, press G, pick a fighter, wear an item) or what
	/// the world does by itself (an enemy, a dart); it never touches the engine's memory. The injected hit goes through the
	/// bridge's own mtb_apply_hit, like Player.Hurt's detour does.
	/// </summary>
	public static class LabScenario
	{
		public static bool Active { get; private set; }
		/// <summary>True: the player is NOT made immune (damage tests need Terraria's own hurt path alive).</summary>
		public static bool Mortal { get; private set; }
		public static bool KeepHostiles { get; private set; }
		public static string Name { get; private set; } = "";
		public static string FighterName { get; private set; }
		public static int FighterCkind { get; private set; } = -1;
		public static float? RivalDx { get; private set; }
		public static float RivalFacing { get; private set; } = -1f;
		public static int RivalCkind { get; private set; } = EngineSession.MarioCharKind;

		private const string Version = "1";
		private static string FirePath => Path.Combine(Main.SavePath, "melee_fire.jsonl");

		private sealed class OpDef
		{
			public string Kind, Name;
			public int At;
			public JsonElement J;
		}

		private static JsonDocument _doc;
		private static readonly List<List<OpDef>> OpsByBeat = new();
		private static readonly List<string> BeatLabels = new();
		private static JsonElement _config;
		private static bool _hasConfig;
		private static int _gx0, _gy0, _gx1, _gy1;
		private static bool _hasGrid;
		private static int _totalFrames;

		private static StringBuilder _buf = new();
		private static int _sinceFlush;
		private static bool _begun, _ended;
		private static Point _origin;
		private static uint _frame0;
		private static uint _seq = 1_000_000;

		private sealed class Tracked { public string Name; public int Who; public string Type; public int Id; public bool Pin; public Vector2 PinPos; }
		private static readonly List<Tracked> Npcs = new();
		private sealed class Emitter { public string Name; public float X, Y, VX; public int Every, Damage; public uint Next; public int Count; }
		private static readonly List<Emitter> Emitters = new();
		private sealed class BuffRepeat { public int[] Buffs; public int Every; public uint Next; }
		private static BuffRepeat _buffRepeat;
		private sealed class MeshDue { public uint Frame; public string Tag; }
		private static readonly List<MeshDue> MeshDues = new();
		private static readonly HashSet<string> RanOps = new();

		// ------------------------------------------------------------------ load

		/// <summary>From LabScript.BuildScript. True: the scenario's beats replaced the script.</summary>
		public static bool TryLoad(Mod mod, List<LabScript.Beat> script)
		{
			string path = Environment.GetEnvironmentVariable("MELEE_SCENARIO");
			if (string.IsNullOrWhiteSpace(path))
				return false;
			try
			{
				_doc?.Dispose();
				_doc = JsonDocument.Parse(File.ReadAllText(path));
				JsonElement root = _doc.RootElement;
				Name = Str(root, "name", Path.GetFileNameWithoutExtension(path));
				Mortal = Bool(root, "mortal", false);
				KeepHostiles = Bool(root, "keep_hostiles", false);
				FighterName = root.TryGetProperty("fighter", out JsonElement fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() : null;
				FighterCkind = Int(root, "ckind", -1);
				RivalDx = null;
				if (root.TryGetProperty("rival", out JsonElement rv) && rv.ValueKind == JsonValueKind.Object)
				{
					RivalDx = (float)Dbl(rv, "dx_u", 120);
					RivalFacing = (float)Dbl(rv, "facing", -1);
					RivalCkind = Int(rv, "ckind", EngineSession.MarioCharKind);
				}
				_hasConfig = root.TryGetProperty("config", out _config) && _config.ValueKind == JsonValueKind.Object;
				_hasGrid = root.TryGetProperty("grid", out JsonElement g) && g.ValueKind == JsonValueKind.Object;
				if (_hasGrid)
				{
					_gx0 = Int(g, "x0", -70); _gy0 = Int(g, "y0", -30); _gx1 = Int(g, "x1", 70); _gy1 = Int(g, "y1", 10);
				}
				script.Clear();
				OpsByBeat.Clear();
				BeatLabels.Clear();
				_totalFrames = 0;
				foreach (JsonElement b in root.GetProperty("beats").EnumerateArray())
				{
					string label = b.GetProperty("label").GetString();
					int frames = b.GetProperty("frames").GetInt32();
					script.Add(new LabScript.Beat(label, frames,
						stickX: (float)Dbl(b, "stickX", 0), stickY: (float)Dbl(b, "stickY", 0),
						cStickX: (float)Dbl(b, "cStickX", 0), cStickY: (float)Dbl(b, "cStickY", 0),
						jump: Bool(b, "x", false), attack: Bool(b, "a", false), special: Bool(b, "b", false),
						grab: Bool(b, "z", false), shield: Bool(b, "l", false)));
					var ops = new List<OpDef>();
					if (b.TryGetProperty("ops", out JsonElement os))
						foreach (JsonElement o in os.EnumerateArray())
							ops.Add(new OpDef { Kind = o.GetProperty("op").GetString(), Name = Str(o, "name", null), At = Int(o, "at", 0), J = o });
					OpsByBeat.Add(ops);
					BeatLabels.Add(label);
					_totalFrames += frames;
				}
				Active = true;
				mod.Logger.Info($"[fire] scenario '{Name}' loaded from {path}: {script.Count} beats, {_totalFrames} frames, mortal {Mortal}, keep hostiles {KeepHostiles}");
				return true;
			}
			catch (Exception e)
			{
				Active = false;
				mod.Logger.Error($"[fire] cannot load MELEE_SCENARIO '{path}': {e.GetType().Name}: {e.Message}. The lab plays the normal beats.");
				return false;
			}
		}

		public static void Reset()
		{
			if (!Active)
				return;
			try { if (File.Exists(FirePath)) File.Delete(FirePath); } catch { }
			_buf.Clear();
			_sinceFlush = 0;
			_begun = _ended = false;
			Npcs.Clear();
			Emitters.Clear();
			MeshDues.Clear();
			RanOps.Clear();
			_buffRepeat = null;
		}

		/// <summary>LabScript, right before BuildTestFloor: the scenario's in-memory config (never saved to disk).</summary>
		public static void ApplyConfig(Mod mod)
		{
			if (!Active || !_hasConfig)
				return;
			foreach (JsonProperty sect in _config.EnumerateObject())
			{
				// U04: a section's options may now live on more than one page (Hit Bridge general + advanced; Damage Modes keeps the
				// old section name for the two options that moved to Hit Bridge and Character Select Screen): the first page that has it.
				object[] pages = sect.Name switch
				{
					"hitbridge" => new object[] { ModContent.GetInstance<HitBridgeConfig>(), ModContent.GetInstance<HitBridgeAdvancedConfig>(), ModContent.GetInstance<ExperimentalConfig>() },
					"modes" => new object[] { ModContent.GetInstance<ModesConfig>(), ModContent.GetInstance<HitBridgeConfig>(), ModContent.GetInstance<CssConfig>() },
					_ => null,
				};
				if (pages == null)
				{
					mod.Logger.Warn($"[fire] config section '{sect.Name}' is unknown");
					continue;
				}
				foreach (JsonProperty kv in sect.Value.EnumerateObject())
				{
					object inst = null;
					FieldInfo f = null;
					foreach (object page in pages)
					{
						if (page == null)
							continue;
						f = page.GetType().GetField(kv.Name, BindingFlags.Public | BindingFlags.Instance);
						if (f == null)   // saved but not listed in the menu (Newtonsoft.Json.JsonProperty on a private field)
							foreach (FieldInfo hidden in page.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
								if (hidden.GetCustomAttribute<Newtonsoft.Json.JsonPropertyAttribute>()?.PropertyName == kv.Name)
									f = hidden;
						if (f != null)
						{
							inst = page;
							break;
						}
					}
					if (f == null)
					{
						mod.Logger.Warn($"[fire] config {sect.Name}.{kv.Name} does not exist");
						continue;
					}
					object v = kv.Value.ValueKind switch
					{
						JsonValueKind.True => true,
						JsonValueKind.False => false,
						JsonValueKind.Number => Convert.ChangeType(kv.Value.GetDouble(), f.FieldType, CultureInfo.InvariantCulture),
						_ => null,
					};
					if (v != null)
					{
						f.SetValue(inst, v);
						mod.Logger.Info($"[fire] config {sect.Name}.{kv.Name} = {v} (in memory)");
					}
				}
			}
		}

		// ------------------------------------------------------------------ per frame

		/// <summary>From LabScript.PostUpdatePlayers, right before Record(): runs the ops due at this beat frame.</summary>
		public static void BeforeRecord(Mod mod, Player p, MeleePlayer mp, int beat, int beatFrame, string label)
		{
			if (!Active || _ended)
				return;
			uint now = Main.GameUpdateCount;
			try
			{
				if (!_begun)
					Begin(mod, p, mp, now);
				if (beat >= 0 && beat < OpsByBeat.Count)
					foreach (OpDef o in OpsByBeat[beat])
						if (o.At == beatFrame)
							RunOp(mod, p, mp, o, beat, beatFrame);
				RunEmitters(p, now);
				RunBuffRepeat(p, now);
				for (int i = MeshDues.Count - 1; i >= 0; i--)
					if (now >= MeshDues[i].Frame)
					{
						WriteMesh(MeshDues[i].Tag);
						MeshDues.RemoveAt(i);
					}
			}
			catch (Exception e)
			{
				mod.Logger.Error($"[fire] op failed at beat {beat} '{label}' frame {beatFrame}: {e}");
				Line("{\"ev\":\"op\",\"f\":" + now + ",\"bi\":" + beat + ",\"bf\":" + beatFrame + ",\"op\":\"error\",\"err\":\"" + Esc(e.Message) + "\"}");
			}
		}

		/// <summary>From LabScript.PostUpdatePlayers, right after Record(): the probe row of this frame.</summary>
		public static void AfterRecord(Mod mod, Player p, MeleePlayer mp, int beat, string label)
		{
			if (!Active || _ended || !_begun)
				return;
			try
			{
				var c = CultureInfo.InvariantCulture;
				var sb = new StringBuilder(320);
				sb.Append("{\"f\":").Append(Main.GameUpdateCount).Append(",\"bi\":").Append(beat).Append(",\"b\":\"").Append(Esc(label)).Append('"');
				sb.Append(",\"hp\":[").Append(p.statLife).Append(',').Append(p.statLifeMax2).Append(']');
				sb.Append(",\"dead\":").Append(p.dead ? 1 : 0);
				sb.Append(",\"dbf\":[");
				bool first = true;
				for (int i = 0; i < p.buffType.Length; i++)
					if (p.buffType[i] > 0 && p.buffTime[i] > 0)
					{
						if (!first) sb.Append(',');
						sb.Append(p.buffType[i]);
						first = false;
					}
				sb.Append(']');
				if (MeleeModes.HasSlot0)
				{
					var m = MeleeModes.Slot0;
					sb.Append(",\"m\":[").Append(m.HpLeft).Append(',').Append(m.HpMax).Append(',').Append(m.StocksLeft).Append(',').Append(m.PlayerState)
					  .Append(',').Append(m.DamageInt).Append(',').Append(m.MatchOver).Append(',').Append(m.FlagsB2).Append(']');
				}
				sb.Append(",\"r\":").Append((int)MeleeModes.AppliedRules).Append(",\"an\":").Append(MeleeModes.AnchorActive ? 1 : 0);
				if (Npcs.Count > 0)
				{
					Vector2 feet = Feet(p);
					sb.Append(",\"n\":[");
					bool f1 = true;
					foreach (Tracked t in Npcs)
					{
						NPC n = t.Who >= 0 && t.Who < Main.maxNPCs ? Main.npc[t.Who] : null;
						if (n == null || !NpcIs(n, t.Id))
							continue;
						if (!f1) sb.Append(',');
						f1 = false;
						sb.Append("[\"").Append(Esc(t.Name)).Append("\",").Append(t.Who).Append(',').Append(n.life).Append(',')
						  .Append((n.Center.X - feet.X).ToString("F0", c)).Append(',').Append((n.Center.Y - feet.Y).ToString("F0", c)).Append(']');
					}
					sb.Append(']');
				}
				int ph = 0, pf = 0, pt = 0, mn = 0;
				for (int i = 0; i < Main.maxProjectiles; i++)
				{
					Projectile pr = Main.projectile[i];
					if (!pr.active) continue;
					if (pr.hostile) ph++;
					if (TerrariaLockout.IsLockedOutTool(pr)) pf++;
					if (TerrariaLockout.IsLockedOutSummon(pr))
					{
						if (Main.projPet[pr.type]) pt++; else mn++;
					}
				}
				sb.Append(",\"ph\":").Append(ph).Append(",\"pf\":").Append(pf).Append(",\"pt\":").Append(pt).Append(",\"mn\":").Append(mn);
				sb.Append(",\"set\":").Append(SetFlags(p));
				if (NativeAudio.Available && NativeAudio.Status(out MtbAudioStatus st) >= 0)
				{
					float peak = 0f;
					int pairs = NativeAudio.ReadPcm(_pcm);
					for (int i = 0; i < pairs * 2 && i < _pcm.Length; i++)
						peak = Math.Max(peak, Math.Abs(_pcm[i]));
					sb.Append(",\"sn\":[").Append(st.State).Append(',').Append(st.Requests).Append(',').Append(st.Rejected).Append(',').Append(st.FilesRead)
					  .Append(',').Append(st.VoicesRunning).Append(',').Append(peak.ToString("F4", c)).Append(']');
				}
				sb.Append(",\"sd\":[").Append(MeleeAudioSystem.DroppedSteps).Append(',').Append(MeleeAudioSystem.LostSteps).Append(']');
				EngineSession s = EngineDriver.Session;
				if (s?.Mesh != null)
					sb.Append(",\"w\":[").Append(s.Mesh.TileX).Append(',').Append(s.Mesh.TileY).Append(',').Append(s.Mesh.Width).Append(',').Append(s.Mesh.Height).Append(']');
				if (s != null && s.HasRival)
					sb.Append(",\"kb2\":[").Append(s.RivalState.KbVelX.ToString("R", c)).Append(',').Append(s.RivalState.KbVelY.ToString("R", c)).Append(']');
				sb.Append('}');
				Line(sb.ToString());
			}
			catch (Exception e)
			{
				mod.Logger.Warn("[fire] probe row failed: " + e.Message);
			}
		}

		private static readonly float[] _pcm = new float[NativeAudio.MaxPairsPerStep * 2];

		/// <summary>Bit set of the Terraria set bonuses / accessories the lockout must keep off (S10).</summary>
		private static int SetFlags(Player p)
		{
			int b = 0;
			if (p.sporeSac) b |= 1;
			if (p.volatileGelatin) b |= 2;
			if (p.setForbidden) b |= 4;
			if (p.setVortex) b |= 8;
			if (p.setStardust) b |= 16;
			if (p.setSolar) b |= 32;
			if (p.setNebula) b |= 64;
			if (p.vortexStealthActive) b |= 128;
			return b;
		}

		/// <summary>From LabScript.Finish().</summary>
		public static void Finish(Mod mod)
		{
			if (!Active || _ended)
				return;
			if (_begun)
				WriteMesh("end");
			var sb = new StringBuilder("{\"ev\":\"end\",\"f\":").Append(Main.GameUpdateCount);
			sb.Append(",\"tile_reloads\":").Append(TileCollisionStreaming.TileReloads).Append(",\"window_moves\":").Append(TileCollisionStreaming.WindowMoves)
			  .Append(",\"build_failures\":").Append(TileCollisionStreaming.BuildFailures).Append(",\"host_moves\":").Append(TileCollisionStreaming.HostMoves)
			  .Append(",\"dropped\":").Append(MeleeAudioSystem.DroppedSteps).Append(",\"lost\":").Append(MeleeAudioSystem.LostSteps).Append('}');
			Line(sb.ToString());
			Flush();
			_ended = true;
			mod.Logger.Info($"[fire] scenario '{Name}' finished: probe -> {FirePath}");
		}

		// ------------------------------------------------------------------ begin: the origin, the reference snapshot

		private static void Begin(Mod mod, Player p, MeleePlayer mp, uint now)
		{
			_begun = true;
			_frame0 = now;
			Vector2 feet = Feet(p);
			// rel="origin" y = 0 is the TOP ROW OF THE LAB FLOOR (make_scenarios.py). Not Floor(feet.Y / 16): a grounded fighter
			// stands 0.0001 u above its floor (Melee's floor walker bias), so feet.Y is a hair under the tile boundary and Floor gave
			// the air row above the floor: every stamp / fill was one row too high (the first lab run: the s01 course floated 16 px).
			int ox = (int)Math.Floor(feet.X / 16f);
			_origin = new Point(ox, SupportRow(ox, feet.Y));
			var sb = new StringBuilder();
			sb.Append("{\"ev\":\"begin\",\"v\":").Append(Version).Append(",\"f\":").Append(now).Append(",\"scenario\":\"").Append(Esc(Name))
			  .Append("\",\"cx\":").Append(_origin.X).Append(",\"cy\":").Append(_origin.Y).Append(",\"pw\":").Append(p.width).Append(",\"ph\":").Append(p.height)
			  .Append(",\"wx\":").Append(Main.maxTilesX).Append(",\"wy\":").Append(Main.maxTilesY)   // the world's size: "respawn at feet tile (x, y)" has to be inside it
			  .Append(",\"fighter\":\"").Append(Esc(FighterName ?? "")).Append("\",\"mortal\":").Append(Mortal ? "true" : "false");
			sb.Append(",\"dbf0\":[");
			bool first = true;
			for (int i = 0; i < p.buffType.Length; i++)
				if (p.buffType[i] > 0 && p.buffTime[i] > 0)
				{
					if (!first) sb.Append(',');
					sb.Append(p.buffType[i]);
					first = false;
				}
			sb.Append("],\"frames\":").Append(_totalFrames);
			if (_hasGrid)
			{
				int x0 = _origin.X + _gx0, x1 = _origin.X + _gx1, y0 = _origin.Y + _gy0, y1 = _origin.Y + _gy1;
				sb.Append(",\"grid\":{\"x0\":").Append(x0).Append(",\"y0\":").Append(y0).Append(",\"w\":").Append(x1 - x0 + 1).Append(",\"h\":").Append(y1 - y0 + 1).Append(",\"rows\":[");
				for (int y = y0; y <= y1; y++)
				{
					if (y > y0) sb.Append(',');
					sb.Append('"');
					for (int x = x0; x <= x1; x++)
						sb.Append(ReadCell(x, y));
					sb.Append('"');
				}
				sb.Append("]}");
			}
			sb.Append('}');
			Line(sb.ToString());
			WriteMesh("before");
		}

		// ------------------------------------------------------------------ ops

		private static readonly string[] SupportedOps = { "fill", "stamp", "kill", "hammer", "place", "npc", "emitter", "hit", "anchor", "fighter", "equip", "buffs", "teleport", "mark", "cpu" };

		private static void RunOp(Mod mod, Player p, MeleePlayer mp, OpDef o, int beat, int beatFrame)
		{
			uint now = Main.GameUpdateCount;
			var cells = new List<(int X, int Y)>();
			string extra = "";
			bool tileOp = false;
			switch (o.Kind)
			{
				case "fill":
				{
					Rect(p, o.J, out int x0, out int y0, out int x1, out int y1);
					char ch = TileChar(Str(o.J, "tile", "air"));
					for (int x = x0; x <= x1; x++)
						for (int y = y0; y <= y1; y++)
						{
							SetTile(x, y, ch);
							cells.Add((x, y));
						}
					FrameAndDirty(x0, y0, x1, y1);
					tileOp = true;
					break;
				}
				case "stamp":
				{
					ResolveBase(p, o.J, out int bx, out int by);
					int ax = bx + Int(o.J, "x", 0), ay = by + Int(o.J, "y", 0), row = 0, minx = int.MaxValue, maxx = int.MinValue;
					foreach (JsonElement r in o.J.GetProperty("art").EnumerateArray())
					{
						string s = r.GetString();
						for (int i = 0; i < s.Length; i++)
						{
							SetTile(ax + i, ay + row, s[i]);
							cells.Add((ax + i, ay + row));
						}
						minx = Math.Min(minx, ax); maxx = Math.Max(maxx, ax + s.Length - 1);
						row++;
					}
					FrameAndDirty(ax, ay, maxx, ay + row - 1);
					tileOp = true;
					break;
				}
				case "kill":
				{
					Rect(p, o.J, out int x0, out int y0, out int x1, out int y1);
					for (int x = x0; x <= x1; x++)
						for (int y = y0; y <= y1; y++)
						{
							if (WorldGen.InWorld(x, y, 2) && Main.tile[x, y].HasTile)
								WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);   // raises GlobalTile.KillTile, like a pickaxe
							cells.Add((x, y));
						}
					extra = ",\"rel\":\"" + Esc(Str(o.J, "rel", "origin")) + "\"";
					tileOp = true;
					break;
				}
				case "hammer":
				{
					ResolveBase(p, o.J, out int bx, out int by);
					int x = bx + Int(o.J, "x", 0), y = by + Int(o.J, "y", 0);
					string shape = Str(o.J, "shape", "half");
					if (shape == "half") WorldGen.PoundTile(x, y);
					else if (shape == "slopeR") WorldGen.SlopeTile(x, y, (int)SlopeType.SlopeDownRight);
					else if (shape == "slopeL") WorldGen.SlopeTile(x, y, (int)SlopeType.SlopeDownLeft);
					else WorldGen.SlopeTile(x, y, 0);
					cells.Add((x, y));
					tileOp = true;
					break;
				}
				case "place":
				{
					ResolveBase(p, o.J, out int bx, out int by);
					int x = bx + Int(o.J, "x", 0), y = by + Int(o.J, "y", 0);
					string kind = Str(o.J, "tile", "brick");
					int type = kind == "platform" ? TileID.Platforms : kind == "spikes" ? TileID.Spikes : TileID.GrayBrick;
					WorldGen.PlaceTile(x, y, type, mute: true, forced: true, plr: -1, style: 0);
					if (kind == "half") WorldGen.PoundTile(x, y);
					else if (kind == "slopeR") WorldGen.SlopeTile(x, y, (int)SlopeType.SlopeDownRight);
					else if (kind == "slopeL") WorldGen.SlopeTile(x, y, (int)SlopeType.SlopeDownLeft);
					cells.Add((x, y));
					tileOp = true;
					break;
				}
				case "npc":
				{
					ResolveBase(p, o.J, out int bx, out int by);
					int tx = bx + Int(o.J, "x", 0);
					float groundY = (by + 0) * 16f;   // by is the support row for fighter-relative ops: the NPC stands on it
					string type = Str(o.J, "type", "BlueSlime");
					if (!TryNpcId(type, out int id))
						throw new InvalidOperationException("unknown NPC type " + type);
					Tracked old = o.Name == null ? null : Npcs.Find(t => t.Name == o.Name && t.Who >= 0 && t.Who < Main.maxNPCs && NpcIs(Main.npc[t.Who], id));
					if (old != null)
					{
						// the same name again RELOCATES that enemy (a pinned one moves its pin): "now it stands on the other side"
						NPC mv = Main.npc[old.Who];
						mv.position = new Vector2(tx * 16 + 8 - mv.width * 0.5f, groundY - mv.height);
						mv.velocity = Vector2.Zero;
						old.PinPos = mv.position;
						extra = ",\"who\":" + old.Who + ",\"type\":\"" + Esc(type) + "\",\"moved\":true";
						break;
					}
					// A NEGATIVE id is a NET ID (GreenSlime = -3: a blue slime re-skinned by NPC.SetDefaultsFromNetId). NPC.NewNPC takes it as is:
					// its IL (tModLoader.dll) calls SetDefaults(Type), which for Type < 0 calls SetDefaultsFromNetId, sets type = NPCID.FromNetId(id)
					// and netID = id; GetAvailableNPCSlot and GiveTownUniqueDataToNPCsThatNeedIt guard Type < 0. So the type spawned is NOT n.type.
					int who = NPC.NewNPC(new EntitySource_Misc("lab"), tx * 16 + 8, (int)groundY, id);
					if (who < 0 || who >= Main.maxNPCs)
						throw new InvalidOperationException("no free NPC slot for " + type);
					NPC n = Main.npc[who];
					if (!NpcIs(n, id))
					{
						string got = "type " + n.type + ", netID " + n.netID;
						n.active = false;   // an enemy the probe could not follow is worse than none
						throw new InvalidOperationException("NPC " + type + " (id " + id + ") spawned as " + got);
					}
					if (o.J.TryGetProperty("life", out JsonElement lf))
						n.lifeMax = n.life = lf.GetInt32();
					bool pin = Bool(o.J, "pin", false);
					Npcs.Add(new Tracked { Name = o.Name ?? type, Who = who, Type = type, Id = id, Pin = pin, PinPos = n.position });
					extra = ",\"who\":" + who + ",\"type\":\"" + Esc(type) + "\",\"life\":" + n.life + ",\"pin\":" + (pin ? "true" : "false");
					break;
				}
				case "emitter":
				{
					ResolveBase(p, o.J, out int bx, out int by);
					var e = new Emitter
					{
						Name = o.Name ?? "emitter",
						X = (bx + Int(o.J, "x", 0)) * 16f + 8f,
						Y = (by + Int(o.J, "y", 0)) * 16f + 8f,
						VX = (float)Dbl(o.J, "speed", 12) * Int(o.J, "dir", -1),
						Every = Math.Max(5, Int(o.J, "every", 50)),
						Damage = Int(o.J, "damage", 20),
						Next = now,
						Count = Int(o.J, "count", 0),
					};
					Emitters.Add(e);
					extra = ",\"x\":" + e.X.ToString("F0", CultureInfo.InvariantCulture) + ",\"y\":" + e.Y.ToString("F0", CultureInfo.InvariantCulture) + ",\"every\":" + e.Every;
					break;
				}
				case "hit":
					extra = InjectHit(o);
					break;
				case "anchor":
				{
					string mode = Str(o.J, "mode", "toggle");
					Vector2 feet = Feet(p);
					if (mode == "place") MeleeModes.PlaceAnchor(feet);
					else if (mode == "remove") MeleeModes.RemoveAnchor();
					else MeleeModes.ToggleAnchor(feet);
					extra = ",\"mode\":\"" + mode + "\",\"active\":" + (MeleeModes.AnchorActive ? "true" : "false") +
					        ",\"feet\":[" + feet.X.ToString("F1", CultureInfo.InvariantCulture) + "," + feet.Y.ToString("F1", CultureInfo.InvariantCulture) + "]";
					if (MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out Rectangle box))
						extra += ",\"box\":[" + box.Left + "," + box.Top + "," + box.Right + "," + box.Bottom + "]";
					break;
				}
				case "fighter":
				{
					int ck = Int(o.J, "ckind", EngineSession.MarioCharKind);
					EngineDriver.LabCharKind = ck;
					EngineDriver.SelectFighter(ck);
					extra = ",\"ckind\":" + ck;
					break;
				}
				case "equip":
					extra = Equip(p, o.J);
					break;
				case "buffs":
				{
					var list = new List<int>();
					foreach (JsonElement b in o.J.GetProperty("buffs").EnumerateArray())
						list.Add(b.GetInt32());
					_buffRepeat = new BuffRepeat { Buffs = list.ToArray(), Every = Math.Max(1, Int(o.J, "every", 60)), Next = now };
					extra = ",\"buffs\":[" + string.Join(",", list) + "],\"every\":" + _buffRepeat.Every;
					break;
				}
				case "teleport":
				{
					// What a teleporter / potion of return does to the engine: Terraria moves the player, EngineDriver re-creates the
					// fighter at the feet ("fighter created (resync"), and the modes carry the life across (MatchLife).
					int dx = Int(o.J, "dx", 0), dy = Int(o.J, "dy", 0);
					p.position += new Vector2(dx * 16f, dy * 16f);
					p.velocity = Vector2.Zero;
					p.fallStart = (int)(p.position.Y / 16f);
					extra = ",\"dx\":" + dx + ",\"dy\":" + dy;
					break;
				}
				case "mark":
					mod.Logger.Info($"[fire] mark '{o.Name}' f={now} beat {beat} frame {beatFrame}: {Str(o.J, "text", "")}");
					break;
				case "cpu":
					// agent:cpu-dummy (docs/TERRASMASH_MODES.md "CPU de entrenamiento"): an original mode's match with CPU dummies.
					extra = CpuDummies.LabStartMatch(p, o.J);
					break;
				default:
					throw new InvalidOperationException("unknown op '" + o.Kind + "'");
			}

			var sb = new StringBuilder("{\"ev\":\"op\",\"f\":").Append(now).Append(",\"bi\":").Append(beat).Append(",\"bf\":").Append(beatFrame)
				.Append(",\"op\":\"").Append(o.Kind).Append("\",\"name\":").Append(o.Name == null ? "null" : "\"" + Esc(o.Name) + "\"");
			CopyMeta(sb, o.J);
			sb.Append(extra);
			if (tileOp)
			{
				sb.Append(",\"cells\":[");
				for (int i = 0; i < cells.Count && i < 6000; i++)
				{
					if (i > 0) sb.Append(',');
					sb.Append('[').Append(cells[i].X).Append(',').Append(cells[i].Y).Append(",\"").Append(Esc(ReadCell(cells[i].X, cells[i].Y).ToString())).Append("\"]");
				}
				sb.Append(']');
			}
			sb.Append('}');
			Line(sb.ToString());
			if (tileOp && o.Name != null)
				MeshDues.Add(new MeshDue { Frame = now + 14, Tag = "after:" + o.Name });
			mod.Logger.Info($"[fire] op '{o.Name ?? o.Kind}' ({o.Kind}) at f={now}, beat {beat} '{BeatLabels[beat]}' frame {beatFrame}");
		}

		/// <summary>Any extra property of an op named in "meta"-style keys the analyzer needs is copied to the event (ko, may_ko, expect_added...).</summary>
		private static void CopyMeta(StringBuilder sb, JsonElement j)
		{
			foreach (string k in new[] { "ko", "may_ko", "expect_added", "slot", "percent", "angle" })
			{
				if (!j.TryGetProperty(k, out JsonElement v))
					continue;
				sb.Append(",\"").Append(k).Append("\":");
				switch (v.ValueKind)
				{
					case JsonValueKind.String: sb.Append('"').Append(Esc(v.GetString())).Append('"'); break;
					case JsonValueKind.True: sb.Append("true"); break;
					case JsonValueKind.False: sb.Append("false"); break;
					default: sb.Append(v.GetRawText()); break;
				}
			}
		}

		private static string InjectHit(OpDef o)
		{
			EngineSession s = EngineDriver.Session;
			int slot = Int(o.J, "slot", 0);
			int rc;
			if (s == null || !s.HasFighter || (slot == 1 && !s.HasRival))
				rc = MeleeCore.E_NO_FIGHTER;
			else
			{
				if (!HitBridgeNative.Available)
					HitBridgeNative.TryBind();
				MtbFighterState v = slot == 1 ? s.RivalState : s.State;
				int dir = Int(o.J, "dir", 1) >= 0 ? 1 : -1;
				var h = new MtbIncomingHit
				{
					ApplyFrame = s.State.Frame,
					VictimSlot = slot,
					VictimSub = 0,
					Damage = (float)Dbl(o.J, "percent", 10),
					KbAngle = Int(o.J, "angle", 361),
					KbGrowth = (uint)Int(o.J, "kbg", 100),
					SetKb = 0,
					BaseKb = (uint)Int(o.J, "bkb", 20),
					Element = 0,
					HurtHeight = -1,
					SrcX = v.PosX - dir * 12f,
					SrcY = v.PosY + 6f,
					SrcVelX = 0f,
					SrcVelY = 0f,
					Flags = HitBridgeNative.HiEnvironment,
					SourceKind = 3,
					SourceIndex = -1,
					SourceGen = 0,
					Seq = ++_seq,
				};
				rc = HitBridgeNative.ApplyHit(ref h);
			}
			return ",\"rc\":" + rc + ",\"apply_frame\":" + (s != null ? s.State.Frame : 0);
		}

		private static string Equip(Player p, JsonElement j)
		{
			var done = new List<string>();
			int acc = 3, count = 0;
			if (j.TryGetProperty("items", out JsonElement items))
				foreach (JsonElement it in items.EnumerateArray())
				{
					string name = it.GetString();
					int id = ItemOf(name);
					if (id <= 0) { done.Add("?" + name); continue; }
					var item = new Item();
					item.SetDefaults(id);
					int slot;
					if (item.headSlot >= 0) slot = 0;
					else if (item.bodySlot >= 0) slot = 1;
					else if (item.legSlot >= 0) slot = 2;
					else slot = acc++;
					p.armor[slot] = item;
					done.Add(name);
					count++;
				}
			int pet = 0;
			if (j.TryGetProperty("pets", out JsonElement pets))
				foreach (JsonElement it in pets.EnumerateArray())
				{
					int id = ItemOf(it.GetString());
					if (id <= 0 || pet > 1) continue;
					var item = new Item();
					item.SetDefaults(id);
					p.miscEquips[pet++] = item;
					done.Add(it.GetString());
					count++;
				}
			if (j.TryGetProperty("buffs", out JsonElement bf))
			{
				var list = new List<int>();
				foreach (JsonElement b in bf.EnumerateArray())
					list.Add(b.GetInt32());
				_buffRepeat = new BuffRepeat { Buffs = list.ToArray(), Every = Math.Max(1, Int(j, "every", 60)), Next = Main.GameUpdateCount };
			}
			return ",\"ok\":" + (count > 0 ? "true" : "false") + ",\"items\":[" + string.Join(",", done.ConvertAll(s => "\"" + Esc(s) + "\"")) + "]";
		}

		private static void RunBuffRepeat(Player p, uint now)
		{
			if (_buffRepeat == null || now < _buffRepeat.Next)
				return;
			_buffRepeat.Next = now + (uint)_buffRepeat.Every;
			foreach (int b in _buffRepeat.Buffs)
				p.AddBuff(b, 3600);
		}

		private static void RunEmitters(Player p, uint now)
		{
			foreach (Emitter e in Emitters)
			{
				if (now < e.Next)
					continue;
				e.Next = now + (uint)e.Every;
				int idx = Projectile.NewProjectile(new EntitySource_Misc("lab"), e.X, e.Y, e.VX, 0f, ProjectileID.PoisonDart, e.Damage, 2f, Main.myPlayer);
				if (idx >= 0 && idx < Main.maxProjectiles)
				{
					Projectile pr = Main.projectile[idx];
					pr.hostile = true;
					pr.friendly = false;
					pr.trap = true;   // what a dart trap's projectile is
				}
			}
		}

		/// <summary>ModSystem.PostUpdateNPCs: pinned enemies stay where they were put (their life still changes).</summary>
		public static void PinNpcs()
		{
			if (!Active)
				return;
			foreach (Tracked t in Npcs)
			{
				if (!t.Pin || t.Who < 0 || t.Who >= Main.maxNPCs)
					continue;
				NPC n = Main.npc[t.Who];
				if (!n.active)
					continue;
				n.position = t.PinPos;
				n.velocity = Vector2.Zero;
			}
		}

		// ------------------------------------------------------------------ tiles

		private static Vector2 Feet(Player p) => new(p.position.X + p.width * 0.5f, p.position.Y + p.height);

		private static Vector2 RivalFeet()
		{
			EngineSession s = EngineDriver.Session;
			return s != null && s.HasRival ? EngineDriver.UnitsToWorld(s.RivalState.PosX, s.RivalState.PosY) : Vector2.Zero;
		}

		/// <summary>The (column, row) a rect's x/y are relative to: the origin tile, or a fighter's column and support row.</summary>
		private static void ResolveBase(Player p, JsonElement j, out int bx, out int by)
		{
			string rel = Str(j, "rel", "origin");
			if (rel == "origin")
			{
				bx = _origin.X; by = _origin.Y;
				return;
			}
			Vector2 feet = rel == "rival" ? RivalFeet() : Feet(p);
			bx = (int)Math.Floor(feet.X / 16f);
			by = SupportRow(bx, feet.Y);
		}

		private static void Rect(Player p, JsonElement j, out int x0, out int y0, out int x1, out int y1)
		{
			ResolveBase(p, j, out int bx, out int by);
			x0 = bx + Int(j, "x0", 0); x1 = bx + Int(j, "x1", 0); y0 = by + Int(j, "y0", 0); y1 = by + Int(j, "y1", 0);
			if (x0 > x1) (x0, x1) = (x1, x0);
			if (y0 > y1) (y0, y1) = (y1, y0);
		}

		private static int SupportRow(int tx, float feetY)
		{
			int y0 = (int)Math.Floor((feetY - 0.5f) / 16f);
			for (int y = y0; y < y0 + 80 && y < Main.maxTilesY - 2; y++)
			{
				Tile t = Main.tile[tx, y];
				if (t.HasTile && !t.IsActuated && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]))
					return y;
			}
			return y0 + 1;
		}

		private static char TileChar(string kind) => kind switch
		{
			"air" => '.', "brick" => '#', "half" => 'h', "slopeR" => '/', "slopeL" => '\\', "platform" => '=', "spikes" => '^',
			_ => throw new InvalidOperationException("unknown tile kind " + kind),
		};

		/// <summary>Writes one cell of the legend (see tools/labfire.py World): . # h / \ = ^ ; ' ' leaves the tile alone.</summary>
		private static void SetTile(int x, int y, char ch)
		{
			if (ch == ' ' || !WorldGen.InWorld(x, y, 3))
				return;
			Tile t = Main.tile[x, y];
			t.ClearEverything();
			if (ch == '.')
				return;
			t.HasTile = true;
			switch (ch)
			{
				case '#': t.TileType = TileID.GrayBrick; break;
				case 'h': t.TileType = TileID.GrayBrick; t.IsHalfBlock = true; break;
				case '/': t.TileType = TileID.GrayBrick; t.Slope = SlopeType.SlopeDownRight; break;
				case '\\': t.TileType = TileID.GrayBrick; t.Slope = SlopeType.SlopeDownLeft; break;
				case '=': t.TileType = TileID.Platforms; t.TileFrameY = 0; break;
				case '^': t.TileType = TileID.Spikes; break;
				default: throw new InvalidOperationException("unknown cell '" + ch + "'");
			}
		}

		private static void FrameAndDirty(int x0, int y0, int x1, int y1)
		{
			WorldGen.RangeFrame(x0, y0, x1, y1);
			TileCollisionStreaming.MarkDirty(x0, y0);
			TileCollisionStreaming.MarkDirty(x1, y1);
		}

		/// <summary>Terraria's raw tile data as the reference alphabet (never through TileCollisionWorld.Classify).</summary>
		private static char ReadCell(int x, int y)
		{
			if (!WorldGen.InWorld(x, y, 1))
				return '#';
			Tile t = Main.tile[x, y];
			if (!t.HasTile || t.IsActuated)
				return '.';
			int type = t.TileType;
			if (TileID.Sets.Platforms[type])
				return '=';
			bool solid = Main.tileSolid[type] && !Main.tileSolidTop[type];
			if (!solid)
				return Main.tileSolidTop[type] && t.TileFrameY == 0 ? '=' : '.';
			if (type == TileID.Spikes)
				return '^';
			if (t.IsHalfBlock)
				return 'h';
			switch (t.Slope)
			{
				case SlopeType.SlopeDownRight: return '/';
				case SlopeType.SlopeDownLeft: return '\\';
				case SlopeType.SlopeUpLeft:
				case SlopeType.SlopeUpRight: return 'c';
				default: return '#';
			}
		}

		// ------------------------------------------------------------------ mesh events

		/// <summary>Installed bridge surfaces (x0,y0,x1,y1). Empty means this mesh laid none, so a later probe can clear an earlier one.</summary>
		private static string GapSpanJson(CollisionMesh m)
		{
			float[] spans = m.GapSpans;
			if (spans == null || spans.Length < 4)
				return "[]";
			var c = CultureInfo.InvariantCulture;
			var sb = new StringBuilder();
			sb.Append('[');
			for (int i = 0; i + 3 < spans.Length; i += 4)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append('[');
				sb.Append(spans[i].ToString("0.##", c)).Append(',');
				sb.Append(spans[i + 1].ToString("0.##", c)).Append(',');
				sb.Append(spans[i + 2].ToString("0.##", c)).Append(',');
				sb.Append(spans[i + 3].ToString("0.##", c));
				sb.Append(']');
			}
			sb.Append(']');
			return sb.ToString();
		}

		private static void WriteMesh(string tag)
		{
			EngineSession s = EngineDriver.Session;
			CollisionMesh m = s?.Mesh;
			if (m == null)
				return;
			Line("{\"ev\":\"mesh\",\"f\":" + Main.GameUpdateCount + ",\"tag\":\"" + Esc(tag) + "\",\"lines\":" + m.LineCount + ",\"floors\":" + m.Floors +
			     ",\"platforms\":" + m.Platforms + ",\"ceilings\":" + m.Ceilings + ",\"rwalls\":" + m.RightWalls + ",\"lwalls\":" + m.LeftWalls +
			     ",\"slopes\":" + m.Slopes + ",\"ledges\":" + m.Ledges + ",\"loads\":" + s.CollisionLoads + ",\"skipped\":" + s.SkippedReloads +
			     ",\"gap_spans\":" + GapSpanJson(m) + "}");
		}

		// ------------------------------------------------------------------ output + json helpers

		private static void Line(string json)
		{
			_buf.Append(json).Append('\n');
			if (++_sinceFlush >= 120)
				Flush();
		}

		private static void Flush()
		{
			_sinceFlush = 0;
			if (_buf.Length == 0)
				return;
			try { File.AppendAllText(FirePath, _buf.ToString()); }
			catch (Exception e) { ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[fire] probe write failed: " + e.Message); }
			_buf.Clear();
		}

		private static string Esc(string s)
		{
			if (s == null) return "";
			var sb = new StringBuilder(s.Length + 4);
			foreach (char c in s)
			{
				if (c == '"' || c == '\\') sb.Append('\\').Append(c);
				else if (c < 0x20) sb.Append(' ');
				else sb.Append(c);
			}
			return sb.ToString();
		}

		private static string Str(JsonElement j, string k, string d) => j.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : d;
		private static bool Bool(JsonElement j, string k, bool d) => j.TryGetProperty(k, out JsonElement v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : d;
		private static int Int(JsonElement j, string k, int d) => j.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : d;
		private static double Dbl(JsonElement j, string k, double d) => j.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : d;

		// <npc-names> (tools/fire/npcnames/ compiles exactly this region against the real tModLoader.dll: selftest_fire.py case [6])
		/// <summary>The NPC id for a scenario's "type": an NPCID field name ("BlueSlime", "GreenSlime") or a number. NEGATIVE ids are
		/// Terraria's NET IDs (NPCID.GreenSlime = -3 ... NPCID.Slimeling = -1), valid from -65 to -1; positive ones from 1 to NPCID.Count - 1.
		/// False for 0 (NPCID.None), for a name that is not an NPC (NetIdMap, Count, Sets, NegativeIDCount = -66) and for out-of-range numbers.</summary>
		private static bool TryNpcId(string name, out int id)
		{
			id = 0;
			if (string.IsNullOrEmpty(name))
				return false;
			if (!int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
			{
				FieldInfo f = typeof(NPCID).GetField(name, BindingFlags.Public | BindingFlags.Static);
				if (f == null || !f.IsLiteral)   // only the constants: GetRawConstantValue throws on NetIdMap / Count, which are readonly fields
					return false;
				object v = f.GetRawConstantValue();
				if (v is short sh) id = sh;
				else if (v is int i) id = i;
				else return false;
			}
			return id < 0 ? id > NPCID.NegativeIDCount : id > 0 && id < NPCID.Count;
		}

		/// <summary>An NPC is the requested id: a negative id is a net id (netID), a positive one the type (netID == type for those).</summary>
		private static bool NpcIdMatches(int type, int netId, int id) => id < 0 ? netId == id : type == id;
		// </npc-names>

		private static bool NpcIs(NPC n, int id) => n.active && NpcIdMatches(n.type, n.netID, id);

		private static int ItemOf(string name)
		{
			if (string.IsNullOrEmpty(name)) return 0;
			if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return n;
			FieldInfo f = typeof(ItemID).GetField(name, BindingFlags.Public | BindingFlags.Static);
			return f != null && f.GetRawConstantValue() is short sh ? sh : f != null && f.GetRawConstantValue() is int i ? i : 0;
		}
	}

	/// <summary>LAB ONLY: keeps the scenario's pinned enemies in place (the one ModSystem hook the class above cannot be).</summary>
	public class LabScenarioSystem : ModSystem
	{
		public override void PostUpdateNPCs() => LabScenario.PinNpcs();
	}
}
