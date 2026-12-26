# SPDX-License-Identifier: GPL-3.0-or-later
"""dualreader (2026-10-23, bug R8-1): the controller reader used ONE input path at a time. Now the inventory the Controllers screen and the slots
read holds BOTH XInput's pads and SDL's (FNA) pads every tick, de-duplicated by facts only. The jobs and the controls live here so other agents
can add their own blocks beside this one.

 1. An SDL view whose path is "XInput#n" is the SAME device as XInput user n (that user is asked at once, never waited for); a view SDL proves to be
    an XInput device by its interface (IG_) or driver is one XInput lists; neither is an entry. Everything else SDL opened itself is its own entry.
    A proven Steam twin stays one controller (ControllerSlots.ProvenTwin). No timer, no comparison of what the pads press, no dependence on SDL's order.
 2. Beside XInput's list SDL's own devices are the extras (index 4 + the FNA index); with no XInput pad they are the primary list as before.
    The device tracker follows SDL's controllers by their instance id (a hard key) across the switch.
 3. An entry nobody assigned never plays (not published); once it holds a slot of the Controllers screen it does. The screen reads every present entry.
 4. The consumers read each controller through its own API (prompts, mechanisms), the match setup's automatic rules know the primary list only.
 5. Round 2 (Sol's review): admission belongs to the DEVICE, not to the index range (a pad born beside XInput's list never plays without a slot, also
    when the last XInput pad leaves and it moves to the primary list; a pad born on the primary list plays by the old rules only while the slots are not
    in charge, also when SDL cannot be asked and its reads carry no key - round 3); a read in which SDL could not be asked does not orphan a slot (the key is held and re-attached); the select screen joins a controller
    that does not play (A, Start, LB + RB through the slots, a waiting slot reclaimed).

Each control puts one rule back the way it must not be; the dualreader suite must fail for each. The glue the suite reads as text is checked by
cutting one needle (dualreader-glue-<check>-control).
"""


def jobs(common):
    out = [("dualreader-new", "dualreader", [common], 0)]
    for check in ("screen-mask", "screen-raw", "admit", "admits-rule", "pair", "update", "family", "mech", "primary", "dual-source", "keys", "system-bridge",
                  "css-unassigned", "css-unassigned-join", "css-hook", "legacy", "join-any", "outside-echo"):
        out.append((f"dualreader-glue-{check}-control", "dualreader", [common, check], 1))
    return out


def mutations():
    ident = "Common/Input/PadIdentity.cs"
    devices = "Common/Input/PadDevices.cs"
    reader = "Common/Input/MeleeGamepads.cs"
    css = "Common/UI/Css/CssInput.cs"
    suite = "dualreader"
    return [
        # SDL's XInput#n path is no longer told from a device of its own: every SDL view of an XInput pad is an echo entry
        ("dr-path-xinput", suite, ident, 'if (path != null && path.StartsWith("XInput#", StringComparison.Ordinal)) // dr-path-xinput',
         'if (false) // dr-path-xinput'),
        # the XInput interface (IG_) and the 'x' / 'r' drivers no longer prove an XInput device
        ("dr-xinput-interface", suite, ident,
         "if (driver == 'x' || driver == 'r' || path != null && path.IndexOf(\"IG_\", StringComparison.OrdinalIgnoreCase) >= 0) // dr-xinput-interface",
         "if (false) // dr-xinput-interface"),
        # Steam's virtual pad opened by SDL as a device of its own is listed beside XInput's list (an echo of the virtual pad)
        ("dr-steam-virtual", suite, ident, "if (vendor == PadIdentity.SteamVendor && product == PadIdentity.SteamVirtualProduct) // dr-steam-virtual",
         "if (false) // dr-steam-virtual"),
        # SDL's instance id is not the key the tracker follows
        ("dr-view-key", suite, ident, "Key = instance >= 0 ? instance + 1 : externalKey; // dr-view-key", "Key = 0; // dr-view-key"),
        # the user SDL names is waited for (the recheck) instead of asked at once
        ("dr-ask-named", suite, reader, "forced |= 1 << _views[i].XInputUser;   // dr-ask-named", "forced |= 0;   // dr-ask-named"),
        # SDL's own devices are not the primary list when XInput has none (the old wait, or nothing)
        ("dr-own-primary", suite, reader, "int show = _ownMask;   // dr-own-primary", "int show = 0;   // dr-own-primary"),
        # a view SDL proves is XInput's is played with when XInput does not answer (a timer-like takeover)
        ("dr-ghost", suite, reader, "int show = _ownMask;   // dr-own-primary", "int show = _ownMask | _userMask | _backedMask;   // dr-own-primary"),
        # a machine without XInput reads nothing through SDL
        ("dr-no-xinput", suite, reader, "show |= _fnaMask; // dr-no-xinput", "{ } // dr-no-xinput"),
        # every FNA view is an extra, own or not
        ("dr-extra-own", suite, reader, "if ((_ownMask & (1 << j)) == 0) // dr-extra-own", "if (false) // dr-extra-own"),
        # a view SDL cannot be asked about is listed beside XInput's list
        ("dr-unknown", suite, reader, "_unknownMask |= 1 << i; // dr-unknown", "_ownMask |= 1 << i; // dr-unknown"),
        # the reader never asks the source for SDL's own devices
        ("dr-extras", suite, reader, "extra = dual.ReadExtras(_pads, _keys) << PrimaryPads;   // dr-extras", "extra = 0;   // dr-extras"),
        # an extra plays without holding a slot
        ("dr-admitted", suite, reader, "if (admitted != null && admitted(device)) // dr-admitted", "if (true) // dr-admitted"),
        ("dr-mask", suite, reader, "if (Published(i)) // dr-mask", "if (IsPresent(i)) // dr-mask"),
        ("dr-get", suite, reader, "=> Published(index) ? _pads[index] : default; // dr-get", "=> IsPresent(index) ? _pads[index] : default; // dr-get"),
        # round 2 (Sol S1): admission by the index range - every pad of the primary list plays, whoever it was before
        ("dr-born", suite, reader, "return index < PrimaryPads && _devices.BornInPrimary(device) && (LegacyRules?.Invoke() ?? true); // dr-born",
         "return index < PrimaryPads; // dr-born"),
        # ... and the old rule kept after the slots took charge
        ("dr-born-always", suite, reader, "return index < PrimaryPads && _devices.BornInPrimary(device) && (LegacyRules?.Invoke() ?? true); // dr-born",
         "return index < PrimaryPads && _devices.BornInPrimary(device); // dr-born"),
        # ... and no old rule at all for the SDL-only case
        ("dr-born-never", suite, reader, "return index < PrimaryPads && _devices.BornInPrimary(device) && (LegacyRules?.Invoke() ?? true); // dr-born",
         "return false; // dr-born"),
        # round 2 (Sol S3): a device that left the inventory is forgotten at once / a key without a read does not follow its device
        ("dr-hold", suite, devices, "if (id[i] == 0 && _held.TryGetValue(hard, out long heldDevice)) // dr-hold", "if (false && _held.TryGetValue(hard, out long heldDevice)) // dr-hold"),
        ("dr-carry-key", suite, devices, "key[i] = _key[q]; // dr-carry-key", "key[i] = 0; // dr-carry-key"),
        # round 3 (Sol S1, the bridge): an SDL read without a key is published before its device and its admission are asked
        ("dr-keyless", suite, reader, "if (index < PrimaryPads && Route == GamepadRoute.XInput) // dr-xinput-users",
         "if (index < PrimaryPads && (Route == GamepadRoute.XInput || _keys[index] == 0)) // dr-xinput-users"),
        # a read allocates again (a closure made on every read)
        ("dr-alloc", suite, devices, "_used.RemoveWhere(_gone);", "_used.RemoveWhere(d => Array.IndexOf(_id, d) < 0 && !_held.ContainsValue(d));"),
        # round 2 (Sol S2): the select screen's request rule
        ("dr-un-playing", suite, css, "if (on && known && (playingMask & (1 << k)) == 0 // un-join", "if (on && known // un-join"),
        ("dr-un-known", suite, css, "if (on && known && (playingMask & (1 << k)) == 0 // un-join", "if (on && (playingMask & (1 << k)) == 0 // un-join"),
        # the Controllers screen cannot see an entry that holds no slot
        ("dr-raw", suite, reader, ": IsPresent(index) ? _pads[index] : default; // dr-raw", ": IsConnected(index) ? _pads[index] : default; // dr-raw"),
        # a device is not followed by SDL's instance across a switch of reader
        ("dr-key", suite, devices, "_key[q] == hard) // dr-key", "false) // dr-key"),
        # a switch of reader gives one device to two entries
        ("dr-rekey-claim", suite, devices, "if (Array.IndexOf(id, previous) < 0)   // dr-rekey-claim", "if (true)   // dr-rekey-claim"),
    ]
