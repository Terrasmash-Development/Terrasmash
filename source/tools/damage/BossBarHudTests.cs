// SPDX-License-Identifier: GPL-3.0-or-later
// S18-H2 (2026-12-25): the percent panels and Terraria's boss life bar. The real HudPainter, HudLayout (the player's converted
// hud_layout.json when TERRASMASH_TEST_DATA is set, else the stand-in, and then the two checks of where the panels are report TEST SKIP),
// BossBarClearance and BossBarHud hook draw into a recording canvas; the bar is where BigProgressBarHelper.DrawFancyBar puts it
// (456 x 22 centred at (screenW / 2, screenH - 50) in UI units, its frame picture from 24 px above the bar). Argument: <HudSystem.cs>.
using MeleeTerraria.Common.UI.Hud;

namespace Microsoft.Xna.Framework.Graphics { public class SpriteBatch { } }
namespace Terraria
{
	public class NPC { }
	public struct UiMatrix { public float M22; }
	public static class Main { public static UiMatrix UIScaleMatrix; }
}
namespace Terraria.DataStructures
{
	public struct Vec { public float X, Y; }
	public struct BossBarDrawParams { public Vec BarCenter; }
}
namespace Terraria.ModLoader
{
	public class GlobalBossBar
	{
		public virtual void PostDraw(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, Terraria.NPC npc,
		                             Terraria.DataStructures.BossBarDrawParams drawParams) { }
	}
}

internal static class BossBarHudTests
{
	private static int _checks, _failed, _skipped;

	private static void Check(bool ok, string what)
	{
		_checks++;
		if (ok) return;
		_failed++;
		if (_failed <= 12) Console.WriteLine("FAIL " + what);
	}

	/// <summary>A check of where Melee's own layout puts the panels.</summary>
	private static void Layout(bool ok, string what)
	{
		if (MeleeTerraria.Common.Configs.TestData.Real)
			Check(ok, what);
		else if (++_skipped == 1)
			Console.WriteLine("TEST SKIP needs converted data: the panels' places in every view (hud_layout.json)");
	}

	private sealed class Recorder : IHudCanvas
	{
		public readonly List<(string Key, float X, float Y, float W, float H)> Quads = new();
		public bool Picture(string key, float x, float y, float w, float h, float u0, float v0, float u1, float v1, HudColor tint, int alpha)
		{
			Quads.Add((key, x, y, w, h));
			return true;
		}
		public void Rect(float x, float y, float w, float h, HudColor c, int alpha) => Quads.Add(("rect", x, y, w, h));
		public void Text(string s, float x, float y, float height, HudColor c, int alpha) => Quads.Add(("text " + s, x, y, 0f, height));   // the timer without pictures
		public float TextWidth(string s, float height) => 0;
	}

	/// <summary>One HUD frame as HudSystem.Draw makes it, after the boss bar layer (or without a bar).</summary>
	private static (float Lift, Recorder All) Frame(HudLayout l, HudView v, List<HudPlayer> players, HudPainter.Placement placement, HudClock clock)
	{
		float lift = HudPainter.PanelLift(l, v, players, placement, BossBarClearance.Take());
		var c = new Recorder();
		HudPainter.Draw(c, l, v, players, clock, placement, lift);
		return (lift, c);
	}

	private static int Main(string[] args)
	{
		var screens = new (int W, int H, float Ui)[]
		{
			(1280, 720, 1f), (1366, 768, 1f), (1920, 1080, 1f), (1920, 1080, 1.5f), (1920, 1080, 2f), (2560, 1440, 1f), (3440, 1440, 1f), (1280, 960, 1f),
		};
		HudLayout l = HudLayout.Default();
		if (MeleeTerraria.Common.Configs.TestData.Real)
		{
			l = HudLayout.Parse(File.ReadAllText(Path.Combine(MeleeTerraria.Common.Configs.DiscData.Folder("hud"), "hud_layout.json")), out string why);
			if (l == null) { Console.WriteLine("TEST FAIL hud_layout.json: " + why); return 1; }
		}
		var hook = new BossBarHud();
		foreach (var placement in new[] { HudPainter.Placement.Versus, HudPainter.Placement.ByPlayerCount })
			foreach (var (W, H, ui) in screens)
				for (int n = 1; n <= 4; n++)
				{
					string where = $"{placement} {W}x{H} UI {ui * 100:0}% n={n}";
					int vw = Math.Min(W, (int)Math.Round(H * 16.0 / 9)), vh = Math.Min(H, (int)Math.Round(W * 9.0 / 16));
					var view = new HudView((W - vw) / 2, (H - vh) / 2, vw, vh);
					var players = new List<HudPlayer>();
					for (int i = 0; i < n; i++)
					{
						var p = new HudPlayer { Slot = i, ColorIndex = i };
						p.Panel.Anims = l.NumAnims;
						p.Panel.Create(188, false, true, false);
						for (int k = 0; k < 40; k++) p.Panel.Think(false);   // the converted digits rise from under the screen first
						p.Stocks.Create(0, 5);
						p.Stocks.Update(5);
						players.Add(p);
					}
					var clock = new HudClock();
					clock.Start(120);
					clock.UpdateTimers();

					var canonical = new Recorder();
					HudPainter.Draw(canonical, l, view, players, clock, placement);
					BossBarClearance.Reset();
					var none = Frame(l, view, players, placement, clock);
					Check(none.Lift == 0f && none.All.Quads.SequenceEqual(canonical.Quads), $"{where}: without a bar the HUD is Melee's, to the pixel");

					// The boss bar layer, then the HUD layer of the same frame.
					BossBarClearance.Reset();
					Terraria.Main.UIScaleMatrix.M22 = ui;
					float screenHeightUi = (int)(H / ui);
					hook.PostDraw(null, null, new Terraria.DataStructures.BossBarDrawParams { BarCenter = new Terraria.DataStructures.Vec { X = W / ui / 2f, Y = screenHeightUi - 50f } });
					var bar = Frame(l, view, players, placement, clock);
					float frameTop = (screenHeightUi - 50f - 11f - 24f) * ui;

					var timerOnly = new Recorder();
					HudPainter.Draw(timerOnly, l, view, new List<HudPlayer>(), clock, placement);
					int timer = timerOnly.Quads.Count;
					Layout(timer > 0 && bar.All.Quads.Count == canonical.Quads.Count && bar.All.Quads.Count > timer + 5 * n, $"{where}: every panel quad is still drawn");
					Check(bar.All.Quads.Take(timer).SequenceEqual(canonical.Quads.Take(timer)), $"{where}: the timer does not move");
					var panels = bar.All.Quads.Skip(timer).ToList();
					float bottom = panels.Count > 0 ? panels.Max(q => q.Y + q.H) : 0f;
					Check(bottom <= frameTop + 0.01f, $"{where}: a panel ends at y {bottom:0.0}, under the boss bar frame at {frameTop:0.0}");
					Layout(panels.All(q => q.Y > view.Y + view.H * 0.5f), $"{where}: the panels stay in the lower half");
					float overlap = canonical.Quads.Skip(timer).Max(q => q.Y + q.H) - frameTop;
					Check(bar.Lift >= 0f && bar.Lift <= Math.Max(0f, overlap + BossBarClearance.Gap * ui + 1f), $"{where}: no higher than needed (lift {bar.Lift:0.0})");

					// The next frame the bar is gone: back to Melee's place.
					var after = Frame(l, view, players, placement, clock);
					Check(after.Lift == 0f && after.All.Quads.SequenceEqual(canonical.Quads), $"{where}: the panels come back when the bar is gone");
				}

		// S21 lote OO 6: Terraria's invasion bar, bottom right. Its title box is centred 80 above the screen's bottom (UI units).
		int lifted = 0;
		foreach (var placement in new[] { HudPainter.Placement.Versus, HudPainter.Placement.ByPlayerCount })
			foreach (var (W, H, ui) in new (int, int, float)[] { (1280, 960, 1f), (1024, 768, 1f), (1920, 1080, 1f), (1920, 1080, 2f), (2560, 1440, 2f), (3440, 1440, 1f) })
				for (int n = 1; n <= 4; n++)
				{
					string where = $"invasion {placement} {W}x{H} UI {ui * 100:0}% n={n}";
					int vw = Math.Min(W, (int)Math.Round(H * 16.0 / 9)), vh = Math.Min(H, (int)Math.Round(W * 9.0 / 16));
					var view = new HudView((W - vw) / 2, (H - vh) / 2, vw, vh);
					var players = new List<HudPlayer>();
					for (int i = 0; i < n; i++)
					{
						var p = new HudPlayer { Slot = i, ColorIndex = i };
						p.Panel.Anims = l.NumAnims;
						p.Panel.Create(188, false, true, false);
						for (int k = 0; k < 40; k++) p.Panel.Think(false);   // the converted digits rise from under the screen first
						p.Stocks.Create(0, 5);
						p.Stocks.Update(5);
						players.Add(p);
					}
					var none = new Recorder();
					HudPainter.Draw(none, l, view, players, null, placement);
					float left = (int)(W / ui - 240) * ui, top = (int)(H / ui - 102) * ui;
					bool covered = none.Quads.Any(q => q.X + q.W > left && q.Y + q.H > top);
					BossBarClearance.Reset();
					BossBarClearance.NoteInvasion((int)(W / ui), (int)(H / ui), ui);
					var (barLeft, barTop) = BossBarClearance.TakeInvasion();
					float lift = HudPainter.CornerLift(l, view, players, placement, barLeft, barTop);
					var after = new Recorder();
					HudPainter.Draw(after, l, view, players, null, placement, lift);
					Check(!after.Quads.Any(q => q.X + q.W > left && q.Y + q.H > top), $"{where}: a panel is under the invasion bar (lift {lift:0.0})");
					Check(lift == 0f || covered || none.Quads.Any(q => q.X + q.W > left - 4f * ui * H / 720f), $"{where}: panels far from the corner are not raised (lift {lift:0.0})");
					if (lift > 0f) lifted++;
					Check(BossBarClearance.TakeInvasion().Left == float.PositiveInfinity, $"{where}: the invasion bar is forgotten");
				}
		Layout(lifted > 0, "invasion: some layout puts a panel under the bar");

		string system = File.ReadAllText(args[0]);
		Check(system.Contains("On_Main.DrawInvasionProgress += NoteInvasionBar;") && system.Contains("HudPainter.CornerLift(assets.Layout, view, Ordered, placement, barLeft, barTop)"),
			"HudSystem is told of the invasion bar and raises the panels by it");
		Check(system.Contains("ModifyInterfaceLayers(List<GameInterfaceLayer> layers) => BossBarClearance.Reset();"), "HudSystem forgets last frame's bar before the layers draw");
		Check(system.Contains("HudPainter.PanelLift(assets.Layout, view, Ordered, placement, BossBarClearance.Take())")
		      && system.Contains("HudPainter.Draw(_canvas, assets.Layout, view, Ordered, Clock, placement, lift);"), "HudSystem.Draw raises the panels by the bar it was told of");

		Console.WriteLine(_failed == 0 ? $"TEST PASS boss bar and HUD ({_checks} checks{(_skipped == 0 ? "" : $", {_skipped} skipped")})" : $"TEST FAIL boss bar and HUD ({_failed} of {_checks})");
		return _failed == 0 ? 0 : 1;
	}
}
