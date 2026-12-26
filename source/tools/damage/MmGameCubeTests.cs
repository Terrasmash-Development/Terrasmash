// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

var sample = new GamepadSample { Connected = true, Labels = FaceLabels.GameCube,
    LeftX = GamepadSample.Axis(20992), LeftY = GamepadSample.Axis(-20224),
    RightX = GamepadSample.Axis(17920), RightY = GamepadSample.Axis(-17920),
    LeftTrigger = 0.66f, RightTrigger = 0.99f };
#if !BEFORE
var usb = new GameCubeUsbPad();
var rest = new GamepadSample { Connected = true, LeftX = GamepadSample.Axis(512), LeftY = GamepadSample.Axis(256) };
usb.Apply(ref rest, false, false);
if (!rest.IsNeutral)
    return Fail("a newly connected pad must center both sticks");
usb.Apply(ref sample, true, false);
var tilted = new GamepadSample { Connected = true, LeftX = 0.6f, LeftY = 0.05f };
var held = new GameCubeUsbPad();
held.Apply(ref tilted, false, false);
var released = new GamepadSample { Connected = true };
held.Apply(ref released, false, false);
if (tilted.LeftX < 0.9f || released.LeftX != 0f)
    return Fail($"a stick held when the pad connects is not its center: {tilted.LeftX} then {released.LeftX}");
#endif
MeleePad pad = GamepadMapping.ToMeleePad(sample);
if (pad.StickX != 80 || pad.StickY != -80 || pad.CStickX != 70 || pad.CStickY != -70)
    return Fail($"GameCube units expected 80/-80/70/-70, got {pad.StickX}/{pad.StickY}/{pad.CStickX}/{pad.CStickY}");
if (!pad.Held(PadButton.L) || pad.Held(PadButton.R) || pad.TriggerL != 92 || pad.TriggerR != 138)
    return Fail("digital L/R must follow the switches independently of analog travel");

foreach (var labels in new[] { FaceLabels.Xbox, FaceLabels.Unknown, FaceLabels.Nintendo })
foreach (var map in new[] { ButtonMap.Nintendo, ButtonMap.Xbox, ButtonMap.GameCube })
{
    for (int i = short.MinValue; i <= short.MaxValue; i++)
    {
        byte t = (byte)(i & 255);
        var modern = GamepadSample.FromXInput(0xF330, t, (byte)(255 - t), (short)i, (short)~i, (short)~i, (short)i);
        modern.Labels = labels;
        var current = GamepadMapping.ToMeleePad(modern, map);
        ButtonMap expectedMap = labels == FaceLabels.Nintendo ? ButtonMap.Nintendo : map;
        int x = (int)(Math.Clamp(i / 32767f, -1f, 1f) * 80f);
        int y = (int)(Math.Clamp(~i / 32767f, -1f, 1f) * 80f);
        PadButton buttons = PadButton.A | PadButton.B | PadButton.X | PadButton.Y | PadButton.Z | PadButton.Start;
        if (t / 255f >= 0.95f) buttons |= GamepadMapping.Bit(expectedMap.LeftTriggerFull);
        if ((255 - t) / 255f >= 0.95f) buttons |= GamepadMapping.Bit(expectedMap.RightTriggerFull);
        if (current.StickX != x || current.StickY != y || current.CStickX != y || current.CStickY != x
            || current.TriggerL != (int)(t / 255f * 140f) || current.TriggerR != (int)((255 - t) / 255f * 140f)
            || current.Buttons != buttons)
            return Fail($"legacy differential at axis {i}, trigger {t}, family {labels}");
    }
}
Console.WriteLine("TEST PASS A: GameCube center and digital clicks; 589824 legacy axis/trigger samples");
return 0;

static int Fail(string reason)
{
    Console.WriteLine("TEST FAIL A: " + reason);
    return 1;
}
