// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Mechanisms;
using MeleeTerraria.Common.UI.Prompts;

// traps-switches round 2: the wiring MechanismSystem calls. A skipped Decide (character select, stage select, the start lock, the pause,
// any path that returns before it) arms a release and keeps a press that already belonged to a mechanism. P2-P4 are judged by their own
// fighter, and their plates stay when P1 is the Terrarian. Space and the left button are two presses. A pad that leaves and comes back
// changes the device key. Nana steps on plates with her own body. The prompt names only a source that can toggle. run_private.py runs this
// as "mechwire-new"; the mw-* controls put one rule back and must fail. Exit 0 = every TEST passed.
// MechanismSystem itself is the Terraria adapter (Wiring, the session, the pads): these tests run the functions it calls.

static class MechWireTests
{
	static int _n, _fail;

	static void Test(string name, bool ok)
	{
		_n++;
		Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name);
		if (!ok)
			_fail++;
	}

	const int W = MechanismGeometry.BodyWidth, H = MechanismGeometry.BodyHeight;
	const int PI = 50, PJ = 50;

	static int Walk(FighterStepHistory h, int slot, int life, IEnumerable<(float X, float Y)> feet)
	{
		int hits = 0;
		foreach (var (fx, fy) in feet)
		{
			FighterStepHistory.BodyFromFeet(fx, fy, out float x, out float y);
			h.Advance(slot, x, y, life, out float ox, out float oy);
			if (PlateRules.NormalPlateEnters(PI, PJ, x, y, ox, oy, W, H))
				hits++;
		}
		return hits;
	}

	static IEnumerable<(float, float)> WalkAcross(float from, float to, float step, float feetY = 816f)
	{
		for (float x = from; x <= to; x += step)
			yield return (x, feetY);
	}

	/// <summary>What MechanismSystem.Decide does with the gate and the sources, without a world: see the slot, then step.</summary>
	static PressSources.Result Decide(PressSources press, SkipWatch watch, int slot, bool padHeld, bool keyHeld, bool inReach,
		bool uiBlocked, bool sessionReady, bool p1HasFighter, bool human, bool bodyless, bool deviceChanged)
	{
		watch.SawDecide(slot);
		bool blocked = PortGate.PressBlocked(slot, uiBlocked, sessionReady, p1HasFighter, human, bodyless);
		return press.Step(slot, padHeld, slot == 0 ? keyHeld : false, !blocked && inReach, blocked, deviceChanged);
	}

	static void Barrier()
	{
		var press = new PressSources();
		var watch = new SkipWatch();
		watch.CloseFrame(press);
		var across = press.Step(1, true, false, true, false, false);
		Test("a press held across a skipped Decide does not toggle", !across.Activate && !across.SuppressPad);
		press.Step(1, false, false, true, false, false);
		watch.SawDecide(1);
		watch.CloseFrame(press);
		var again = press.Step(1, true, false, true, false, false);
		Test("a new press after that release toggles", again.Activate && again.SuppressPad);

		var held = new PressSources();
		var skipped = new SkipWatch();
		var first = held.Step(1, true, false, true, false, false);
		Test("the press in reach toggles once", first.Activate && first.SuppressPad);
		skipped.CloseFrame(held);
		var still = held.Step(1, true, false, false, false, false);
		Test("a skipped Decide keeps a press that already belonged to a mechanism", !still.Activate && still.SuppressPad);

		var keys = new PressSources();
		var keyWatch = new SkipWatch();
		keyWatch.CloseFrame(keys);
		var space = keys.Step(0, false, true, true, false, false);
		Test("space held across a skipped Decide does not toggle", !space.Activate && !space.SuppressKey);

		var seen = new PressSources();
		var saw = new SkipWatch();
		saw.SawDecide(2);
		saw.CloseFrame(seen);
		var edge = seen.Step(2, true, false, true, false, false);
		Test("a frame whose Decide ran does not ask for a release", edge.Activate);

		var world = new PressSources();
		var frames = new SkipWatch();
		frames.CloseFrame(world);
		Decide(world, frames, 1, false, false, true, false, true, false, true, false, false);
		frames.CloseFrame(world);
		var p2 = Decide(world, frames, 1, true, false, true, false, true, false, true, false, false);
		var p1 = Decide(world, frames, 0, true, false, true, false, true, false, true, false, false);
		Test("P2 toggles while P1 has no fighter", p2.Activate && p2.SuppressPad);
		Test("P1 does not toggle without a fighter", !p1.Activate);
	}

	static void Sources()
	{
		var p = new PressSources();
		var outFirst = p.Step(0, false, true, false, false, false);
		Test("space held out of reach consumes nothing", !outFirst.Activate && !outFirst.SuppressKey && !outFirst.SuppressPad);
		var padEdge = p.Step(0, true, true, true, false, false);
		Test("the pad's new press still toggles while space is held", padEdge.Activate && padEdge.SuppressPad && !padEdge.SuppressKey);

		var pad = new PressSources();
		pad.Step(0, true, false, true, false, false);
		var keyEdge = pad.Step(0, true, true, true, false, false);
		Test("a new space press toggles on its own and the pad stays consumed", keyEdge.Activate && keyEdge.SuppressKey && keyEdge.SuppressPad);

		var both = new PressSources();
		var same = both.Step(0, true, true, true, false, false);
		Test("two edges in one tick are one activation and each source is consumed", same.Activate && same.SuppressPad && same.SuppressKey);

		var keyOnly = new PressSources();
		keyOnly.Step(0, false, true, true, false, false);
		var changed = keyOnly.Step(0, false, true, true, false, true);
		Test("a new pad does not drop the keyboard's press", !changed.Activate && changed.SuppressKey && !changed.SuppressPad);

		var blocked = new PressSources();
		blocked.Step(1, true, false, true, true, false);
		var opened = blocked.Step(1, true, false, true, false, false);
		Test("a press that started while blocked is not a new press when the screen opens", !opened.Activate && !opened.SuppressPad);
	}

	static void Ports()
	{
		Test("P2 presses while P1 has no fighter", !PortGate.PressBlocked(1, false, true, false, true, false));
		Test("P1 with a fighter presses", !PortGate.PressBlocked(0, false, true, true, true, false));
		Test("P1 without a fighter does not", PortGate.PressBlocked(0, false, true, false, true, false));
		Test("a CPU does not press", PortGate.PressBlocked(1, false, true, true, false, false));
		Test("a bodyless human does not press", PortGate.PressBlocked(2, false, true, true, true, true));
		Test("a menu blocks every port", PortGate.PressBlocked(1, true, true, true, true, false) && PortGate.PressBlocked(0, true, true, true, true, false));
		Test("no session blocks every port", PortGate.PressBlocked(1, false, false, true, true, false));
		Test("an invalid slot is blocked", PortGate.PressBlocked(4, false, true, true, true, false) && PortGate.PressBlocked(-1, false, true, true, true, false));
		Test("plates stay up for the companions when P1 is the Terrarian", PortGate.PlatesLive(true, false, true));
		Test("plates stop when nobody is a fighter", !PortGate.PlatesLive(true, false, false));
		Test("plates run for P1's fighter", PortGate.PlatesLive(true, true, false));
		Test("plates stop when the session is down", !PortGate.PlatesLive(false, true, true));
	}

	static void Nana()
	{
		Test("an awake Nana is a plate body", PlateRoster.PartnerBody(1, 14, 1f, 1f));
		Test("no Nana is not", !PlateRoster.PartnerBody(0, 14, 1f, 1f));
		Test("a dead or asleep Nana (action 0 and 11) is not", !PlateRoster.PartnerBody(1, 0, 1f, 1f) && !PlateRoster.PartnerBody(1, 11, 1f, 1f));
		Test("Nana on the respawn platform (action 12) is", PlateRoster.PartnerBody(1, 12, 1f, 1f));
		Test("a non-finite Nana is not", !PlateRoster.PartnerBody(1, 14, float.NaN, 1f) && !PlateRoster.PartnerBody(1, 14, 1f, float.PositiveInfinity));

		int Awake(int exists, int action) => PlateRoster.PartnerBody(exists, action, 1f, 1f) ? Walk(new FighterStepHistory(), 1, 1, WalkAcross(700f, 900f, 4f)) : 0;
		Test("an awake Nana walking onto a plate enters it", Awake(1, 14) == 1);
		Test("a dead Nana does not", Awake(1, 11) == 0);

		var popo = new FighterStepHistory();
		var nana = new FighterStepHistory();
		int popoHits = Walk(popo, 1, 1, new[] { (780f, 816f), (780f, 816f), (780f, 816f) });
		int nanaHits = Walk(nana, 1, 1, WalkAcross(700f, 900f, 4f));
		Test("Popo standing off the plate enters nothing while Nana, on her own history, enters once", popoHits == 0 && nanaHits == 1 && popo.Has(1) && nana.Has(1));
		nana.Forget(1);
		Test("forgetting Nana leaves Popo's history", !nana.Has(1) && popo.Has(1));
		Test("a teleport onto the plate is not an entry for Nana", Walk(nana, 1, 1, new[] { (300f, 816f) }) == 0 && Walk(nana, 1, 1, new[] { (808f, 816f) }) == 0);

		Test("the weighted ids stay apart (P2 254 / Nana 250, P1's partner 251, P1's main 255 is not a partner)",
			PlateRoster.MainOccupant(1) == 254 && PlateRoster.MainOccupant(2) == 253 && PlateRoster.MainOccupant(3) == 252
			&& PlateRoster.MainOccupant(0) == 255 && PlateRoster.PartnerOccupant(0) == 251 && PlateRoster.PartnerOccupant(1) == 250
			&& PlateRoster.PartnerOccupant(2) == 249 && PlateRoster.PartnerOccupant(3) == 248
			&& PlateRoster.MainOccupant(1) != PlateRoster.PartnerOccupant(1));

		var plates = new Plates();
		plates.Weighted.Add((PI, PJ));
		var table = new Table();
		var leader = new Occ { T = table, Who = PlateRoster.MainOccupant(1) };
		var partner = new Occ { T = table, Who = PlateRoster.PartnerOccupant(1) };
		var leaders = new FighterStepHistory();
		var partners = new FighterStepHistory();
		void Step(Occ o, FighterStepHistory hist, float fx)
		{
			FighterStepHistory.BodyFromFeet(fx, 816f, out float x, out float y);
			bool have = hist.Advance(1, x, y, 1, out float ox, out float oy);
			PlateRules.WeightedTransitions(plates, o, x, y, ox, oy, have, W, H);
		}
		Step(leader, leaders, 780f);
		Step(leader, leaders, 800f);
		Test("weighted: the leader steps on, one pulse", leader.Enters == 1 && table.Pulses == 1);
		Step(partner, partners, 830f);
		Step(partner, partners, 808f);
		Test("weighted: Nana steps on too, no second pulse", partner.Enters == 1 && table.Pulses == 1 && table.On[(PI, PJ)].Count == 2);
		Step(leader, leaders, 760f);
		Test("weighted: the leader leaves, Nana still holds it", leader.Leaves == 1 && table.Pulses == 1);
		Step(partner, partners, 860f);
		Test("weighted: Nana leaving last pulses again", partner.Leaves == 1 && table.Pulses == 2);
	}

	static void Connection()
	{
		var c = new PadConnection();
		Test("the first sample only records the pad", !c.Observe(0, true, "guid-a") && c.Generation(0) == 0);
		Test("the same id does not bump", !c.Observe(0, true, "guid-a") && c.Generation(0) == 0);
		Test("losing the pad bumps", c.Observe(0, false, "guid-a") && c.Generation(0) == 1);
		Test("the same pad coming back bumps again", c.Observe(0, true, "guid-a") && c.Generation(0) == 2);
		int flicker = c.Generation(0);
		Test("an empty id does not bump", !c.Observe(0, true, "") && c.Generation(0) == flicker);
		Test("the id after an empty read does not bump", !c.Observe(0, true, "guid-a") && c.Generation(0) == flicker);
		Test("an index outside the ports is ignored", !c.Observe(4, true, "z") && c.Generation(4) == 0);

		var swap = new PadConnection();
		swap.Observe(1, true, "left-pad");
		int beforeSwap = swap.Generation(1);
		bool swapped = swap.Observe(1, true, "right-pad");
		int keyBefore = DeviceIdentity.Pack(1, (int)PromptFamily.Switch, 2, 3, beforeSwap);
		int keyAfter = DeviceIdentity.Pack(1, (int)PromptFamily.Switch, 2, 3, swap.Generation(1));
		Test("a different non-empty id on the same index changes the device key", swapped && keyBefore != keyAfter && (keyBefore & 0xFFFF) == (keyAfter & 0xFFFF));

		var xinput = new PadConnection();
		xinput.Observe(0, true, "xinput");
		Test("two XInput samples with the same id do not bump (a swap the mask never drops is not visible)", !xinput.Observe(0, true, "xinput") && xinput.Generation(0) == 0);

		var back = new PadConnection();
		var press = new PressSources();
		back.Observe(0, true, "pad");
		press.Step(1, false, false, true, false, false);
		int heldBefore = DeviceIdentity.Pack(0, (int)PromptFamily.Xbox, 1, 1, back.Generation(0));
		back.Observe(0, false, null);
		back.Observe(0, true, "pad");
		int heldAfter = DeviceIdentity.Pack(0, (int)PromptFamily.Xbox, 1, 1, back.Generation(0));
		var reconnected = press.Step(1, true, false, true, false, heldBefore != heldAfter);
		Test("reconnecting while the button is held does not toggle", heldBefore != heldAfter && !reconnected.Activate);

		var swapEmpty = new PadConnection();
		swapEmpty.Observe(0, true, "guid-a");
		int kept = swapEmpty.Generation(0);
		Test("an empty read keeps the pad", !swapEmpty.Observe(0, true, "") && swapEmpty.Generation(0) == kept);
		bool becameB = swapEmpty.Observe(0, true, "guid-b");
		Test("GUID A, then empty, then GUID B is a new pad", becameB && swapEmpty.Generation(0) == kept + 1);
		int beforeEmpty = DeviceIdentity.Pack(0, 0, 1, 1, kept);
		int afterEmpty = DeviceIdentity.Pack(0, 0, 1, 1, swapEmpty.Generation(0));
		var across = new PressSources();
		across.Step(0, false, false, true, false, false);
		var heldAcrossEmpty = across.Step(0, true, false, true, false, beforeEmpty != afterEmpty);
		Test("A then empty then B changes the key and a held button does not toggle", beforeEmpty != afterEmpty && !heldAcrossEmpty.Activate);
		Test("no device is its own key", DeviceIdentity.Pack(-1, 1, 1, 1, 9) == -1);
	}

	static bool HasKey(string text, PromptKey key)
	{
		foreach (PromptPart part in PromptTokenizer.Parse(text))
			if (part.Key == key)
				return true;
		return false;
	}

	static bool AnyKey(string text)
	{
		foreach (PromptPart part in PromptTokenizer.Parse(text))
			if (part.IsKey)
				return true;
		return false;
	}

	static void Prompt()
	{
		var none = MechanismPrompt.Format(false, "SPACE", false, PromptFamily.Xbox, false, "Activate");
		Test("keyboard off and no pad draws nothing", !none.Show && none.Text == null);

		var sw = MechanismPrompt.Format(false, "SPACE", true, PromptFamily.Switch, false, "Activate");
		Test("icons off, a Switch pad prints Y and not Space", sw.Text == "Y: Activate" && !sw.Pictures && !sw.Text.Contains("SPACE"));
		var ps = MechanismPrompt.Format(false, null, true, PromptFamily.PlayStation, false, "Activate");
		Test("icons off, a PlayStation pad prints Square", ps.Text == "Square: Activate" && !ps.Pictures);
		var xb = MechanismPrompt.Format(false, null, true, PromptFamily.Xbox, false, "Activate");
		Test("icons off, an Xbox pad prints X", xb.Text == "X: Activate" && !xb.Pictures);
		var gc = MechanismPrompt.Format(false, null, true, PromptFamily.GameCube, false, "On/Off");
		Test("icons off, a GameCube pad prints Y", gc.Text == "Y: On/Off" && !gc.Pictures);

		var key = MechanismPrompt.Format(true, "SPACE", false, PromptFamily.Switch, true, "Activate");
		Test("the keyboard alone names its key, with no picture", key.Text == "SPACE: Activate" && !key.Pictures && !AnyKey(key.Text));

		var bothOff = MechanismPrompt.Format(true, "SPACE", true, PromptFamily.Switch, false, "Activate");
		Test("icons off, both sources name Y and the key", bothOff.Text == "Y / SPACE: Activate" && !bothOff.Pictures && !AnyKey(bothOff.Text));
		var bothOn = MechanismPrompt.Format(true, "SPACE", true, PromptFamily.Switch, true, "Activate");
		Test("icons on, both sources are the atlas word plus the key", bothOn.Text == "X: Activate (SPACE)" && bothOn.Pictures && HasKey(bothOn.Text, PromptKey.PadX));

		var iconSw = MechanismPrompt.Format(false, null, true, PromptFamily.Switch, true, "Activate");
		Test("icons on, a Switch pad uses the atlas word X", iconSw.Text == "X: Activate" && iconSw.Pictures && HasKey(iconSw.Text, PromptKey.PadX));
		var iconPs = MechanismPrompt.Format(false, null, true, PromptFamily.PlayStation, true, "Activate");
		Test("icons on, a PlayStation pad uses the atlas word X", iconPs.Text == "X: Activate" && HasKey(iconPs.Text, PromptKey.PadX));
		var iconGc = MechanismPrompt.Format(false, null, true, PromptFamily.GameCube, true, "Activate");
		Test("icons on, a GameCube pad uses the atlas word Y", iconGc.Text == "Y: Activate" && iconGc.Pictures && HasKey(iconGc.Text, PromptKey.PadY));
	}

	sealed class Plates : IPlateGrid
	{
		public readonly HashSet<(int, int)> Weighted = new();
		public bool IsWeightedPlate(int x, int y) => Weighted.Contains((x, y));
	}

	sealed class Table
	{
		public readonly Dictionary<(int, int), HashSet<int>> On = new();
		public int Pulses;

		public void Into(int x, int y, int who)
		{
			if (!On.TryGetValue((x, y), out var set))
			{
				On[(x, y)] = set = new HashSet<int>();
				Pulses++;
			}
			set.Add(who);
		}

		public void Away(int x, int y, int who)
		{
			if (!On.TryGetValue((x, y), out var set))
				return;
			set.Remove(who);
			if (set.Count == 0)
			{
				On.Remove((x, y));
				Pulses++;
			}
		}
	}

	sealed class Occ : IPlateOccupancy
	{
		public Table T;
		public int Who;
		public int Enters, Leaves;
		public void Enter(int x, int y) { Enters++; T.Into(x, y, Who); }
		public void Leave(int x, int y) { Leaves++; T.Away(x, y, Who); }
	}

	static int Main()
	{
		Barrier();
		Sources();
		Ports();
		Nana();
		Connection();
		Prompt();
		Console.WriteLine($"mechwire: {_n - _fail}/{_n} TEST passed");
		return _fail == 0 ? 0 : 1;
	}
}
