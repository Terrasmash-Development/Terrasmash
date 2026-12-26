// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Input;

using var pipe = new Reports();
long key = 0;
var reader = new Wup028Reader(pipe, () => --key);
try
{
    Require(reader.Start() && reader.Start() && pipe.Starts == 1, "one initialization per open transport");
    byte[] packet = new byte[37];
    packet[0] = args.Contains("before") ? (byte)0 : (byte)0x21;
    Port(packet, 0, 0x10);
    Port(packet, 2, 0x20);
    pipe.Enqueue(packet);
    Require(reader.Poll(10) && reader.Samples[0].Connected && !reader.Samples[1].Connected
        && reader.Samples[2].Connected && !reader.Samples[3].Connected, "only occupied ports in a 0x21 report are connected");
    long first = reader.Keys[0], wireless = reader.Keys[2];
    Require(first < 0 && wireless < 0 && first != wireless, "each connected port has its own key");
    Require(reader.Samples[0].IsNeutral && reader.Samples[2].IsNeutral, "center follows each port's first report");
    packet[2] = 0xFF;
    packet[3] = 0x0B;
    packet[4] = 211;
    packet[5] = 52;
    packet[6] = 180;
    packet[7] = 81;
    packet[8] = 53;
    packet[9] = 141;
    Port(packet, 1, 0x10);
    Port(packet, 3, 0x10);
    pipe.Enqueue(packet);
    reader.Poll(15);
    Require(reader.Samples.All(s => s.Connected), "four independent active ports");
    MeleePad pad = GamepadMapping.ToMeleePad(reader.Samples[0]);
    Require(pad.StickX == 80 && pad.StickY == -79 && pad.CStickX == 55 && pad.CStickY == -47, "calibrated raw axis units and orientation");
    Require(pad.TriggerL == 53 && pad.TriggerR == 140, "raw trigger travel is clamped at 140");
    PadButton expected = PadButton.A | PadButton.B | PadButton.X | PadButton.Y | PadButton.Start | PadButton.L | PadButton.Z
        | PadButton.DPadDown | PadButton.DPadUp | PadButton.DPadLeft | PadButton.DPadRight;
    Require(pad.Buttons == expected, "physical L switch at 53 and no R switch at full analog travel");
    pipe.Enqueue(new byte[8]);
    reader.Poll(40);
    Require(GamepadMapping.ToMeleePad(reader.Samples[0]).Buttons == expected, "short packets do not replace data");
    Require(reader.Poll(200) && reader.Samples.All(s => s.IsNeutral && s.Connected), "a timeout releases stale inputs");
    packet[1] = 0;
    pipe.Enqueue(packet);
    reader.Poll(205);
    Require(!reader.Samples[0].Connected && reader.Keys[0] == 0 && reader.Keys[2] == wireless, "disconnecting one port leaves the others attached");
    Port(packet, 0, 0x10);
    pipe.Enqueue(packet);
    reader.Poll(210);
    Require(reader.Samples[0].IsNeutral && reader.Keys[0] != first, "a reattached port measures a fresh center and gets a new key");
    pipe.Disconnected = true;
    Require(!reader.Poll(220) && reader.Samples.All(s => !s.Connected), "USB loss disconnects all four ports");
    Require(WinUsbGameCubeSource.RetryMs(WinUsbGameCubeSource.State.Absent) == 3000
        && WinUsbGameCubeSource.RetryMs(WinUsbGameCubeSource.State.Unavailable) == 750
        && WinUsbGameCubeSource.RetryMs(WinUsbGameCubeSource.State.DriverMissing) == 750, "with no adapter the reader looks every three seconds");
    Console.WriteLine("TEST PASS C: one startup, 4 ports, exact raw input, malformed packet, timeout, reattach, USB loss");
    return 0;
}
catch (Exception e)
{
    Console.WriteLine("TEST FAIL C: " + e.Message);
    return 1;
}

static void Port(byte[] report, int port, byte status)
{
    int offset = 1 + port * 9;
    report[offset] = status;
    report[offset + 1] = report[offset + 2] = 0;
    report[offset + 3] = 125;
    report[offset + 4] = 131;
    report[offset + 5] = 125;
    report[offset + 6] = 128;
    report[offset + 7] = report[offset + 8] = 0;
}

static void Require(bool result, string description)
{
    if (!result) throw new InvalidOperationException(description);
}

internal sealed class Reports : IWup028Reports
{
    private readonly Queue<byte[]> _packets = new();
    internal bool Disconnected;
    internal int Starts;
    internal void Enqueue(byte[] packet) => _packets.Enqueue((byte[])packet.Clone());
    public bool StartInput() => ++Starts == 1;
    public AdapterReadResult Read(byte[] buffer, out int count)
    {
        count = 0;
        if (Disconnected)
            return AdapterReadResult.Disconnected;
        if (!_packets.TryDequeue(out byte[] next))
            return AdapterReadResult.Timeout;
        count = next.Length;
        next.CopyTo(buffer, 0);
        return AdapterReadResult.Data;
    }
    public void Dispose() { }
}
