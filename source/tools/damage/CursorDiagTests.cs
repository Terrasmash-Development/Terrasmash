// SPDX-License-Identifier: GPL-3.0-or-later
// 2026-10-23, the double cursor of the Terrarian (INVESTIGACION_SOL_DOBLE_CURSOR_20261023): the always-on "[cursor]" diagnostic. Pure: when a line is due
// (CursorDiagPolicy), what it says (CursorDiagFormat), that deciding costs no allocation, and the wiring of the Terraria side (CursorDiagSystem.cs, embedded as
// text). run_private.py runs it as "cursordiag-new" (exit 0); the cd-* controls each break one rule and must exit 1.
using MeleeTerraria.Common.Input;

static class CursorDiagTests
{
	static int _failed, _passed;

	static void Test(string what, bool ok, string detail = "")
	{
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " [" + detail + "]" : "")}");
	}

	// The reported situation: the Terrarian, a controller, Smart Cursor on for the pad, the mouse parked where it was.
	static CursorSnapshot Pad() => new CursorSnapshot
	{
		Terrarian = true, UsingGamepad = true, UsingGamepadUI = false, Mode = "XBoxGamepad",
		SmartCursorUsed = true, SmartWantMouse = false, SmartWantPad = true, ShowGamepadCursor = true,
		MouseX = 640, MouseY = 360, InputMouseX = 640, InputMouseY = 360, RawMouseX = 640, RawMouseY = 360,
		SmartX = 812.5f, SmartY = 401f, Zoom = 1f, UiScale = 1f, ScreenW = 1920, ScreenH = 1080,
	};

	static int Main()
	{
		// ---- who gets a line at all
		{
			var p = new CursorDiagPolicy();
			CursorSnapshot mouse = Pad(); mouse.UsingGamepad = false; mouse.Mode = "Mouse";
			CursorSnapshot fighter = Pad(); fighter.Terrarian = false;
			int lines = 0;
			for (long t = 0; t < 20000; t += 16)
			{
				if (p.Step(in mouse, t) != CursorDiagPolicy.Reason.None) lines++;
				if (p.Step(in fighter, t) != CursorDiagPolicy.Reason.None) lines++;
			}
			Test("a fighter with a controller, and the Terrarian with the mouse, never write a line", lines == 0, lines.ToString());
		}

		// ---- the reported case: a frozen mouse, a smart pointer that follows the stick
		{
			var p = new CursorDiagPolicy();
			CursorSnapshot s = Pad();
			var reasons = new List<(long T, CursorDiagPolicy.Reason R)>();
			for (long t = 1000; t <= 31000; t += 16)
			{
				s.SmartX = 700f + (t % 4000) * 0.1f;   // the pointer moves with the stick every frame
				s.SmartY = 300f + (t % 3000) * 0.05f;
				var r = p.Step(in s, t);
				if (r != CursorDiagPolicy.Reason.None) reasons.Add((t, r));
			}
			bool entered = reasons.Count > 0 && reasons[0].R == CursorDiagPolicy.Reason.Enter && reasons[0].T == 1000;
			int beats = reasons.Count(x => x.R == CursorDiagPolicy.Reason.Heartbeat);
			bool spacing = true;
			for (int i = 1; i < reasons.Count; i++)
				if (reasons[i].T - reasons[i - 1].T < CursorDiagPolicy.HeartbeatMs) spacing = false;
			Test("frozen mouse + moving smart pointer for 30 s: one 'enter' at once, then a heartbeat every 3 s (no more often) while two marks would be drawn",
				entered && beats >= 9 && beats <= 10 && spacing && reasons.Count == 1 + beats, string.Join(",", reasons.Select(x => x.T + ":" + x.R)));
			// with a single mark (Smart Cursor off) there is no heartbeat: the state is not interesting while it does not change
			var q = new CursorDiagPolicy();
			CursorSnapshot one = Pad(); one.SmartCursorUsed = false; one.SmartWantPad = false;
			int oneLines = 0;
			for (long t = 0; t <= 60000; t += 16)
				if (q.Step(in one, t) != CursorDiagPolicy.Reason.None) oneLines++;
			Test("Smart Cursor off (one mark): the 'enter' line and then only the slow beat, one every 20 s (3 in a minute), nothing in between", oneLines == 4, oneLines.ToString());
		}

		// ---- discrete changes
		{
			var p = new CursorDiagPolicy();
			CursorSnapshot s = Pad();
			p.Step(in s, 1000);
			var before = s;
			s.SmartCursorUsed = false;
			Test("a flag that changes inside the minimum gap waits (and is retried, not lost)", p.Step(in s, 1000 + CursorDiagPolicy.MinGapMs - 1) == CursorDiagPolicy.Reason.None
				&& p.Step(in s, 1000 + CursorDiagPolicy.MinGapMs) == CursorDiagPolicy.Reason.Change);
			Test("... and once written it is the state: the next frames are quiet", p.Step(in s, 1000 + CursorDiagPolicy.MinGapMs + 16) == CursorDiagPolicy.Reason.None);
			long t0 = 5000;
			bool allChange = true;
			string which = "";
			void Flip(string name, Func<CursorSnapshot, CursorSnapshot> edit)
			{
				var q = new CursorDiagPolicy();
				CursorSnapshot b = Pad();
				q.Step(in b, t0);
				CursorSnapshot e = edit(b);
				var r = q.Step(in e, t0 + 1000);
				if (r != CursorDiagPolicy.Reason.Change) { allChange = false; which += name + "(" + r + ") "; }
			}
			Flip("padUI", x => { x.UsingGamepadUI = true; return x; });
			Flip("mode", x => { x.Mode = "XBoxGamepadUI"; return x; });
			Flip("smartUsed", x => { x.SmartCursorUsed = false; return x; });
			Flip("wantMouse", x => { x.SmartWantMouse = true; return x; });
			Flip("wantPad", x => { x.SmartWantPad = false; return x; });
			Flip("padCursor", x => { x.ShowGamepadCursor = false; return x; });
			Flip("zoom", x => { x.Zoom = 1.5f; return x; });
			Flip("ui", x => { x.UiScale = 1.25f; return x; });
			Flip("screen", x => { x.ScreenW = 1280; return x; });
			Flip("inventory", x => { x.Inventory = true; return x; });
			Flip("fancy", x => { x.FancyUi = true; return x; });
			Flip("options", x => { x.OptionsWindow = true; return x; });
			Flip("second mark off", x => { x.SmartX = x.MouseX + 0.5f; x.SmartY = x.MouseY; return x; });
			Test("each of the flags the cursor draws from is a meaningful change", allChange, which);
			var jitter = new CursorDiagPolicy();
			CursorSnapshot j = Pad();
			jitter.Step(in j, 0);
			int none = 0;
			for (long t = 16; t < 2900; t += 16)
			{
				j.SmartX = 812.5f + (t % 7);          // the pointer moves, the mouse does not
				j.Zoom = 1f + 0.0004f * (t % 3);      // a rounding wobble below the epsilon
				if (jitter.Step(in j, t) != CursorDiagPolicy.Reason.None) none++;
			}
			Test("a pointer that moves and a zoom that wobbles below 0.001 are not state changes (no line before the heartbeat)", none == 0, none.ToString());
		}

		// ---- the mouse moves
		{
			var p0 = new CursorDiagPolicy();
			CursorSnapshot s0 = Pad(); s0.SmartCursorUsed = false;
			p0.Step(in s0, 0);
			s0.MouseX += CursorDiagPolicy.MouseMovePx - 1;
			var small = p0.Step(in s0, CursorDiagPolicy.MouseMoveGapMs + 3500);
			var p = new CursorDiagPolicy();
			CursorSnapshot s = Pad(); s.SmartCursorUsed = false;
			p.Step(in s, 0);
			s.MouseX += CursorDiagPolicy.MouseMovePx;
			var soon = p.Step(in s, CursorDiagPolicy.MouseMoveGapMs - 1);
			var moved = p.Step(in s, CursorDiagPolicy.MouseMoveGapMs);
			var again = p.Step(in s, CursorDiagPolicy.MouseMoveGapMs + 100);
			Test("Main.mouseX / Y moving 24 px writes a line at most every 1.5 s; 23 px, or the same place again, writes none",
				small == CursorDiagPolicy.Reason.None && soon == CursorDiagPolicy.Reason.None && moved == CursorDiagPolicy.Reason.MouseMoved && again == CursorDiagPolicy.Reason.None,
				$"{small} {soon} {moved} {again}");
			var py = new CursorDiagPolicy();
			CursorSnapshot sy = Pad(); sy.SmartCursorUsed = false;
			py.Step(in sy, 0);
			sy.MouseY -= 40;
			Test("... on either axis", py.Step(in sy, 2000) == CursorDiagPolicy.Reason.MouseMoved);
		}

		// ---- leaving
		{
			var p = new CursorDiagPolicy();
			CursorSnapshot s = Pad();
			p.Step(in s, 1000);
			s.UsingGamepad = false; s.Mode = "Mouse";
			var left = p.Step(in s, 5000);
			var after = p.Step(in s, 5016);
			Test("when the last input stops being a controller after a line was written, one 'leave' line, then silence", left == CursorDiagPolicy.Reason.Leave && after == CursorDiagPolicy.Reason.None, $"{left} {after}");
			var q = new CursorDiagPolicy();
			CursorSnapshot t = Pad();
			q.Step(in t, 1000);
			CursorSnapshot gone = t; gone.Terrarian = false;
			Test("... also when the player stops being the Terrarian", q.Step(in gone, 4000) == CursorDiagPolicy.Reason.Leave);
			// flapping: pad, mouse, pad within the gap: the second 'enter' waits for the gap and is not lost
			var f = new CursorDiagPolicy();
			CursorSnapshot pad = Pad();
			CursorSnapshot mouse = Pad(); mouse.UsingGamepad = false;
			var e1 = f.Step(in pad, 10000);
			var l1 = f.Step(in mouse, 10100);
			var e2soon = f.Step(in pad, 10150);
			var e2 = f.Step(in pad, 10000 + CursorDiagPolicy.MinGapMs);
			Test("pad - mouse - pad inside the minimum gap: the second 'enter' waits for the gap, it does not spam and it is not lost",
				e1 == CursorDiagPolicy.Reason.Enter && l1 == CursorDiagPolicy.Reason.None && e2soon == CursorDiagPolicy.Reason.None && e2 == CursorDiagPolicy.Reason.Enter, $"{e1} {l1} {e2soon} {e2}");
			var never = new CursorDiagPolicy();
			CursorSnapshot m = Pad(); m.UsingGamepad = false;
			Test("a spell that wrote nothing has nothing to say when it ends", never.Step(in m, 0) == CursorDiagPolicy.Reason.None && never.Step(in m, 5000) == CursorDiagPolicy.Reason.None);
		}

		// ---- the text
		{
			CursorSnapshot s = Pad();
			string line = CursorDiagFormat.Line(in s, CursorDiagPolicy.Reason.Heartbeat, 35372);
			const string golden = "[cursor] heartbeat f=35372 terrarian=True pad=True padUI=False mode=XBoxGamepad mouse=(640,360) input=(640,360) raw=(640,360) " +
				"smart=(812.5,401.0) dist=177.3 second=True marks=17@(640,360)+13@(812,401) smartUsed=True wants=mouse:False,pad:True padCursor=True " +
				"zoom=1.00 ui=1.00 screen=1920x1080 menu=inv:False,fancy:False,opts:False";
			Test("the line, exactly: positions, the smart pointer, the preferences, the input mode, the zoom and the menus", line == golden, line);
			CursorSnapshot near = Pad(); near.SmartX = 640.99f; near.SmartY = 360f;
			CursorSnapshot edge = Pad(); edge.SmartX = 641f; edge.SmartY = 360f;
			CursorSnapshot off = Pad(); off.SmartCursorUsed = false;
			Test("vanilla's second mark needs Smart Cursor in use and a pointer at least 1 px away: 0.99 px no, 1.00 px yes, Smart Cursor off no",
				!near.SecondMark && edge.SecondMark && !off.SecondMark && s.SecondMark, $"{near.Distance} {edge.Distance}");
			Test("... the line says 'marks=1' when there is a single mark", CursorDiagFormat.Line(in near, CursorDiagPolicy.Reason.Change, 1).Contains(" second=False marks=1 "));
			CursorSnapshot ui = Pad(); ui.UsingGamepadUI = true; ui.Mode = "XBoxGamepadUI"; ui.Inventory = true;
			string uiLine = CursorDiagFormat.Line(in ui, CursorDiagPolicy.Reason.Change, 2);
			Test("... and the controller-in-a-menu state shows", uiLine.Contains("padUI=True mode=XBoxGamepadUI") && uiLine.Contains("menu=inv:True"), uiLine);
			Test("the text is culture independent", CultureCheck());
		}

		// ---- no per-frame allocation: deciding, in the quiet state and in the frozen-mouse state, allocates nothing
		{
			var p = new CursorDiagPolicy();
			CursorSnapshot s = Pad();
			for (long t = 0; t < 3000; t += 16) { s.SmartX = 700 + t % 50; p.Step(in s, t); }   // warm up the JIT
			long before = GC.GetAllocatedBytesForCurrentThread();
			int lines = 0;
			for (long t = 3000; t < 3000 + 1000 * 16; t += 16)
			{
				s.SmartX = 700 + t % 50;
				s.SmartY = 300 + t % 31;
				if (p.Step(in s, t) != CursorDiagPolicy.Reason.None) lines++;
			}
			long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Test("deciding 1000 frames of the frozen-mouse state allocates no bytes (the text exists only for the " + lines + " lines due)", allocated == 0, allocated + " bytes");
		}

		// ---- the Terraria side, as text
		{
			string sys;
			using (var stream = typeof(CursorDiagTests).Assembly.GetManifestResourceStream("System.cs"))
			{
				if (stream == null) { Test("glue: CursorDiagSystem.cs is embedded in the test", false); return Finish(); }
				using var reader = new StreamReader(stream);
				sys = reader.ReadToEnd().Replace("\r\n", "\n");
			}
			static string Between(string text, string from, string to)
			{
				int a = text.IndexOf(from, StringComparison.Ordinal);
				if (a < 0) return null;
				int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
				return b < 0 ? null : text.Substring(a, b - a);
			}
			string layers = Between(sys, "public override void ModifyInterfaceLayers", "private static bool Sample()");
			Test("glue: the layer is inserted just before the vanilla cursor, so it sees what the cursor is drawn with",
				layers != null && layers.Contains("layers[i].Name == CursorLayer") && layers.Contains("layers.Insert(i, _layer);") && sys.Contains("private const string CursorLayer = \"Vanilla: Cursor\";"));
			string sample = Between(sys, "private static bool Sample()", "return true;\n\t\t}\n\t}");
			bool reads = sample != null && sample.Contains("mp.TerrarianSelected") && sample.Contains("PlayerInput.UsingGamepad;") && sample.Contains("PlayerInput.UsingGamepadUI")
				&& sample.Contains("Main.SmartCursorIsUsed") && sample.Contains("Main.SmartCursorWanted_Mouse") && sample.Contains("Main.SmartCursorWanted_GamePad")
				&& sample.Contains("PlayerInput.smartSelectPointer.GetPointerPosition()") && sample.Contains("PlayerInput.MouseX") && sample.Contains("PlayerInput.MouseInfo.X")
				&& sample.Contains("Main.mouseX") && sample.Contains("Main.GameZoomTarget") && sample.Contains("Main.UIScale") && sample.Contains("PlayerInput.SettingsForUI.ShowGamepadCursor")
				&& sample.Contains("PlayerInput.CurrentInputMode");
			Test("glue: the snapshot reads the Terrarian flag, the input mode, Smart Cursor (used and both wants), Main.mouse, PlayerInput.Mouse, the smart pointer, the zoom and the UI scale", reads);
			Test("glue: a line is written through the mod's logger with the game's frame, and only when the policy asks",
				sample != null && sample.Contains("Policy.Step(in _snap, Clock.ElapsedMilliseconds)") && sample.Contains("reason != CursorDiagPolicy.Reason.None")
				&& sample.Contains("_mod?.Logger.Info(CursorDiagFormat.Line(in _snap, reason, Main.GameUpdateCount))"));
			Test("glue: it never writes the mouse, Smart Cursor or the pointer (a diagnostic only reads)",
				!System.Text.RegularExpressions.Regex.IsMatch(sys, @"(Main\.mouse[XY]|PlayerInput\.Mouse[XY]|SmartCursorWanted_\w+|Main\.SmartCursor\w+|smartSelectPointer\.\w+)\s*(=|\+=|-=)[^=]"));
			Test("glue: the layer and the delegate are made once, in Load (no per-frame allocation)",
				Between(sys, "public override void Load()", "public override void Unload()")?.Contains("new LegacyGameInterfaceLayer(") == true
				&& Between(sys, "public override void ModifyInterfaceLayers", "private static bool Sample()")?.Contains("new ") == false);
		}
		return Finish();
	}

	static bool CultureCheck()
	{
		var saved = System.Globalization.CultureInfo.CurrentCulture;
		try
		{
			System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-ES");
			CursorSnapshot s = Pad();
			return CursorDiagFormat.Line(in s, CursorDiagPolicy.Reason.Enter, 1).Contains("smart=(812.5,401.0)");
		}
		finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
	}

	static int Finish()
	{
		Console.WriteLine($"TEST {(_failed == 0 ? "PASS" : "FAIL")} total {_passed} passed, {_failed} failed");
		return _failed == 0 ? 0 : 1;
	}
}
