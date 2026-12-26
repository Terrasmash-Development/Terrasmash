// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using MeleeTerraria.Common.Input;
using static SdlVirtualFixture;

IntPtr sdl = Init(args[0], args.Contains("preloaded"));
SDL_GetVersion(out byteVersion version);
Console.WriteLine($"SDL {version.Major}.{version.Minor}.{version.Patch}");
try
{
    if (args.Contains("bench"))
    {
        NativeLibrary.SetDllImportResolver(typeof(Microsoft.Xna.Framework.Input.GamePad).Assembly,
            (name, _, _) => name == "SDL2" ? sdl : IntPtr.Zero);
        Benchmark();
        return 0;
    }
    using var inventory = new SdlControllerInventory();
    int[] ports = Enumerable.Range(0, 4).Select(_ => Attach(0x0079, 0x1844, "Mayflash test port")).ToArray();
    int fifth = Attach(0x1234, 0x1111, "Fifth controller");
    Map(fifth, "a:b1,leftx:a0,lefty:a1");

    var samples = new GamepadSample[4];
    var views = new SdlView[4];
    void Fill(bool baseline = false, bool rail = false, bool occupied = false)
    {
        for (int slot = 0; slot < ports.Length; slot++)
        {
            samples[slot] = new GamepadSample { Connected = true };
            if (rail && slot == 0)
            {
                samples[slot].LeftX = samples[slot].RightX = -1;
                samples[slot].LeftY = samples[slot].RightY = 1;
            }
            if (occupied && slot == 0)
            {
                samples[slot].Buttons = GamepadButtons.A;
                samples[slot].LeftTrigger = 0.66f;
                SDL_JoystickSetVirtualButton(Handles[ports[0]], GameCubeUsbPad.MayflashLeftClick, 1);
                SDL_JoystickUpdate();
            }
            views[slot] = SdlView.From("virtual", 'v', ports[slot], 0x0079, 0x1844);
        }
        if (!baseline)
            inventory.Fill(samples, views, Handles.ContainsKey);
    }
    Fill(args.Contains("before"));
    Require(samples.Count(s => s.Connected) == 1 && views.Any(v => v.Instance == fifth),
        "four empty ports must leave room for the fifth joystick");
    Fill(occupied: true);
    Require(samples.Count(s => s.Connected) == 2 && views[0].Instance == ports[0] && views.Any(v => v.Instance == fifth)
        && samples[0].HasTriggerSwitches && samples[0].LeftTriggerSwitch && !samples[0].RightTriggerSwitch,
        "an occupied Mayflash port joins with a real click below 95 percent; the fifth controller stays");
    SDL_JoystickSetVirtualButton(Handles[ports[0]], GameCubeUsbPad.MayflashLeftClick, 0);
    SDL_JoystickUpdate();
    Fill();
    Require(samples.Count(s => s.Connected) == 2, "a used port stays connected while idle");
    Fill(rail: true);
    Require(samples.Count(s => s.Connected) == 1 && views.All(v => v.Instance != ports[0]), "empty endpoint sentinel disconnects a used port");
    Console.WriteLine("TEST PASS D: four empty ports, fifth joystick, Mayflash click, idle, empty sentinel");
    if (args.Length > 1)
    {
        Profiles(args[1], args.Contains("before-b"));
        Handovers();
    }
}
catch (Exception e)
{
    Console.WriteLine("TEST FAIL SDL: " + e.Message);
    return 1;
}
finally
{
    if (args.Contains("bench"))
        SdlPads.Instance.Inventory.Dispose();
    Quit();
}
return 0;

static void Benchmark()
{
    Require(SdlJoystickNative.SDL_NumJoysticks() == 0, "benchmark needs an SDL inventory without physical controllers");
    MeleeGamepads.Log = static _ => { };
    // XInput answers "nobody" here, so a pad plugged into this PC does not enter the measure: what is timed is the mod's own reading.
    MeleeGamepads.Source = new SystemGamepadSource(() => true, static (int _, out GamepadSample sample) => { sample = default; return false; },
        SystemGamepadSource.TryReadFna, static () => Environment.TickCount64, SdlPads.Instance);
    Measure("0 SDL pads", 0);
    var ids = new int[4];
    for (ushort i = 0; i < 4; i++)
    {
        ids[i] = Attach(0x1234, (ushort)(0x2000 + i), $"Benchmark pad {i + 1}");
        Map(ids[i], "a:b0,leftx:a0,lefty:a1,rightx:a2,righty:a3");
    }
    SDL_JoystickUpdate();
    Measure("4 SDL pads", 0b1111);
    {
        // The usual case in the game: FNA holds the four pads and the inventory only walks them (FNA cannot open them outside the game).
        var samples = new GamepadSample[4];
        var views = new SdlView[4];
        for (int i = 0; i < 4; i++)
            views[i] = SdlView.From("virtual", 'v', ids[i], 0x1234, 0x2000 + i);
        using var held = new SdlControllerInventory();
        const int asks = 100_000;
        void Walk()
        {
            for (int i = 0; i < 4; i++)
                samples[i] = new GamepadSample { Connected = true };
            held.Fill(samples, views);
        }
        for (int i = 0; i < 10_000; i++)
            Walk();
        long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        for (int i = 0; i < asks; i++)
            Walk();
        double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds / asks;
        Console.WriteLine($"BENCH inventory walk, 4 pads held by FNA: {micros:F3} us/call, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)asks:F3} B/call");
    }
    var bindings = new ControlBinding[ControllerProfile.Count];
    for (int i = 0; i < 6; i++)
        bindings[i] = new ControlBinding(ControlKind.Button, i, 0);
    bindings[ControllerProfile.MoveX] = new ControlBinding(ControlKind.Axis, 0, 1);
    bindings[ControllerProfile.MoveY] = new ControlBinding(ControlKind.Axis, 1, -1);
    ControllerProfiles.Active.Load(Path.Combine(Path.GetTempPath(), "mm-bench-" + Guid.NewGuid().ToString("N"), "profiles.json"));
    foreach (int id in ids)
        ControllerProfiles.Active.Save(ControllerSetupDevice.SdlModel(SdlJoystickNative.SDL_JoystickGetDeviceGUID(Index(id)).ToByteArray()),
            new ControllerProfile { Bindings = bindings });
    Measure("4 SDL pads with a saved mapping", 0b1111);
    // The XInput route: the slots that hold a pad right now, their samples neutral, their identity asked to XInput as in the game.
    int present = 0;
    for (int slot = 0; slot < 4; slot++)
        if (ControllerSetupDevice.XInputModel(slot) != null)
            present |= 1 << slot;
    if (present != 0)
    {
        MeleeGamepads.Source = new SystemGamepadSource(() => true,
            (int slot, out GamepadSample sample) =>
            {
                sample = new GamepadSample { Connected = (present & (1 << slot)) != 0 };
                return sample.Connected;
            }, SystemGamepadSource.TryReadFna, static () => Environment.TickCount64, null);
        Measure($"XInput pads present on this PC (mask {present:x})", present);
    }
    // The XInput route with a saved XInput mapping asks each connected pad's model on every read (state queries only; nothing is sent to a pad).
    for (int slot = 0; slot < 4; slot++)
    {
        if (ControllerSetupDevice.XInputModel(slot) is not string model)
            continue;
        const int asks = 100_000;
        long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        for (int i = 0; i < asks; i++)
            ControllerSetupDevice.XInputModel(slot);
        double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds / asks;
        Console.WriteLine($"BENCH XInput model of slot {slot} ({model}): {micros:F3} us/call, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)asks:F3} B/call");
    }

    static void Measure(string label, int expectedMask)
    {
        const int calls = 100_000, batches = 5;
        ulong frame = 0;
        for (int i = 0; i < 10_000; i++)
            MeleeGamepads.PollFrame(frame++);
        Require(MeleeGamepads.PresentMask == expectedMask, $"{label}: measured mask {MeleeGamepads.PresentMask:x}: {MeleeGamepads.IdentityOf(0)}, joysticks {SdlJoystickNative.SDL_NumJoysticks()}");
        double[] micros = new double[batches];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int batch = 0; batch < batches; batch++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < calls; i++)
                MeleeGamepads.PollFrame(frame++);
            micros[batch] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / calls;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Array.Sort(micros);
        Console.WriteLine($"BENCH {label}: {micros[batches / 2]:F3} us/call median, {micros[0]:F3}–{micros[^1]:F3} range, " +
            $"{allocated / (double)(calls * batches):F3} B/call ({allocated} B / {calls * batches} calls), route {MeleeGamepads.Route}");
    }
}

static void Profiles(string file, bool baseline)
{
    var profiles = ControllerProfiles.Active;
    profiles.Load(file);
    using var inventory = new SdlControllerInventory();
    int unknown = Attach(0x0079, 0x0006, "DragonRise fixture");
    int known = Attach(0x1234, 0x1112, "Known fixture");
    Map(known, "a:b1");
    var devices = new List<ControllerSetupDevice>();
    ControllerSetupDevice.ListSdl(devices);
    if (baseline)
        devices.RemoveAll(d => d.NeedsMapping);
    var unknownDevice = devices.SingleOrDefault(d => d.Id == unknown);
    var knownDevice = devices.Single(d => d.Id == known);
    Require(unknownDevice.NeedsMapping && unknownDevice.Name == "DragonRise fixture" && !knownDevice.NeedsMapping,
        "a joystick without an SDL mapping must appear by name in setup");
    using var reader = new ControllerSetupReader(unknownDevice);
    Require(reader.Read(), "read selected virtual joystick");
    var wizard = new ControllerMappingWizard(reader.State);
    for (int button = 0; button < 6; button++)
    {
        SDL_JoystickSetVirtualButton(Handles[unknown], button, 1);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read binding");
        wizard.Observe(reader.State);
        wizard.Observe(reader.State);
        Require(wizard.Step == button + 1 && wizard.Release, "holding a button must not teach two actions");
        SDL_JoystickSetVirtualButton(Handles[unknown], button, 0);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read release");
        wizard.Observe(reader.State);
    }
    for (int axis = 0; axis < 4; axis++)
    {
        short value = (short)(axis % 2 == 0 ? 24000 : -24000);
        SDL_JoystickSetVirtualAxis(Handles[unknown], axis, value);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read stick");
        wizard.Observe(reader.State);
        SDL_JoystickSetVirtualAxis(Handles[unknown], axis, 0);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read neutral stick");
        wizard.Observe(reader.State);
    }
    foreach (byte direction in new byte[] { 1, 4, 8, 2 })
    {
        SDL_JoystickSetVirtualHat(Handles[unknown], 0, direction);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read hat");
        wizard.Observe(reader.State);
        SDL_JoystickSetVirtualHat(Handles[unknown], 0, 0);
        SDL_JoystickUpdate();
        Require(reader.Read(), "read hat release");
        wizard.Observe(reader.State);
    }
    wizard.Skip();
    Require(wizard.Complete && wizard.Profile.Valid, "complete mapping with an optional binding skipped");
    profiles.Save(unknownDevice.Model, wizard.Profile);
    profiles.Save(knownDevice.Model, wizard.Profile);
    profiles.Load(file);
    Require(profiles.Find(unknownDevice.Model)?.Valid == true && profiles.Find(knownDevice.Model)?.Valid == true, "profiles reload");
    ProfileFiles(file, unknownDevice.Model, knownDevice.Model, wizard.Profile);
    var samples = new GamepadSample[4];
    var views = new SdlView[4];
    Predicate<int> onlyTest = id => id == unknown || id == known;
    inventory.Fill(samples, views, onlyTest);
    SDL_JoystickSetVirtualButton(Handles[unknown], 0, 1);
    SDL_JoystickSetVirtualButton(Handles[known], 0, 1);
    SDL_JoystickSetVirtualHat(Handles[unknown], 0, 1);
    SDL_JoystickSetVirtualAxis(Handles[unknown], 1, -24000);
    SDL_JoystickUpdate();
    Array.Clear(samples);
    Array.Clear(views);
    inventory.Fill(samples, views, onlyTest);
    GamepadSample Read(int id) => samples[Array.FindIndex(views, view => view.Instance == id)];
    var moved = GamepadMapping.ToMeleePad(Read(unknown), ButtonMap.Xbox);
    Require((moved.Buttons & (PadButton.A | PadButton.DPadUp)) == (PadButton.A | PadButton.DPadUp)
        && Read(unknown).LeftY > 0.7f, "an unmapped joystick becomes playable with its own axis and hat");
    Require(GamepadMapping.ToMeleePad(Read(known)).Held(PadButton.A), "a known SDL device can be remapped");
    var changed = (ControlBinding[])wizard.Profile.Bindings.Clone();
    changed[ControllerProfile.Attack] = new ControlBinding(ControlKind.Button, 9, 0);
    profiles.Save(knownDevice.Model, new ControllerProfile { Bindings = changed });
    SDL_JoystickSetVirtualButton(Handles[known], 0, 0);
    SDL_JoystickSetVirtualButton(Handles[known], 9, 1);
    SDL_JoystickUpdate();
    Array.Clear(samples);
    Array.Clear(views);
    inventory.Fill(samples, views, onlyTest);
    Require(GamepadMapping.ToMeleePad(Read(known)).Held(PadButton.A), "a second setup replaces the profile live");
    Detach(unknown);
    Require(!reader.Read(), "wizard observes unplug during capture");
    unknown = Attach(0x0079, 0x0006, "DragonRise fixture");
    Array.Clear(samples);
    Array.Clear(views);
    inventory.Fill(samples, views, onlyTest);
    Require(Read(unknown).Connected, "saved model works on a new SDL instance");

    var raw = new ControllerRawInput();
    var mayflash = new ControllerMappingWizard(raw, mayflash: true);
    for (int i = 0; i < ControllerProfile.Shield; i++)
    {
        raw.Buttons[i] = true;
        mayflash.Observe(raw);
        raw.Buttons[i] = false;
        mayflash.Observe(raw);
    }
    raw.Axes[4] = 30000;
    mayflash.Observe(raw);
    Require(mayflash.Step == ControllerProfile.Shield, "Mayflash setup waits for the switch while L travels");
    raw.Buttons[5] = true;
    mayflash.Observe(raw);
    Require(mayflash.Profile.Bindings[ControllerProfile.Shield].Kind == ControlKind.Button, "Mayflash setup records the digital switch");
    Console.WriteLine("TEST PASS B: raw named joystick, setup and release, axes and hat, reload, remap, reattach, Mayflash switch");
}

static void Handovers()
{
    var profiles = ControllerProfiles.Active;
    using var inventory = new SdlControllerInventory();
    int id = Attach(0x1234, 0x1113, "Handover fixture");
    Map(id, "a:b1,leftx:a0,lefty:a1");
    var samples = new GamepadSample[4];
    var views = new SdlView[4];
    Predicate<int> only = device => device == id;
    void Fill(bool fna = false, GamepadButtons held = GamepadButtons.None)
    {
        Array.Clear(samples);
        Array.Clear(views);
        if (fna)
        {
            samples[0] = new GamepadSample { Connected = true, Buttons = held };
            views[0] = SdlView.From("virtual", 'v', id, 0x1234, 0x1113);
        }
        inventory.Fill(samples, views, only);
    }
    Fill();
    Require(SDL_GameControllerFromInstanceID(id) != IntPtr.Zero, "a mapped controller is read through its game controller handle");
    Fill(fna: true);
    Require(SDL_GameControllerFromInstanceID(id) == IntPtr.Zero, "the handle is closed once FNA reads the controller");
    Fill();
    Require(samples[0].Connected && SDL_GameControllerFromInstanceID(id) != IntPtr.Zero, "and opened again when FNA lets it go");
    var bindings = new ControlBinding[ControllerProfile.Count];
    for (int i = 0; i < 6; i++)
        bindings[i] = new ControlBinding(ControlKind.Button, i, 0);
    bindings[ControllerProfile.MoveX] = new ControlBinding(ControlKind.Axis, 0, 1);
    bindings[ControllerProfile.MoveY] = new ControlBinding(ControlKind.Axis, 1, -1);
    byte[] guid = SdlJoystickNative.SDL_JoystickGetDeviceGUID(Index(id)).ToByteArray();
    profiles.Save(ControllerSetupDevice.SdlModel(guid), new ControllerProfile { Bindings = bindings });
    Fill();
    Require(samples[0].Connected && samples[0].ActionMapped && SDL_GameControllerFromInstanceID(id) == IntPtr.Zero,
        "a remapped controller is read as a joystick and its game controller handle is closed");
    Fill(fna: true, held: GamepadButtons.LeftShoulder | GamepadButtons.Back);
    Require(samples[0].ActionMapped && samples[0].Buttons == GamepadButtons.None
        && samples[0].Unmapped() is { Connected: true, ActionMapped: false, Buttons: GamepadButtons.LeftShoulder | GamepadButtons.Back },
        "a remapped controller FNA reads keeps its own buttons beside the mapped ones");
    Detach(id);
    // plugged in again with the stick held: let go, it rests
    id = Attach(0x1234, 0x1113, "Handover fixture");
    SDL_JoystickSetVirtualAxis(Handles[id], 0, 30000);
    SDL_JoystickUpdate();
    Array.Clear(samples);
    Array.Clear(views);
    inventory.Fill(samples, views, device => device == id);
    Require(samples[0].ActionMapped && samples[0].LeftX > 0.9f, "a stick held while its controller is plugged in moves");
    SDL_JoystickSetVirtualAxis(Handles[id], 0, 0);
    SDL_JoystickUpdate();
    Array.Clear(samples);
    Array.Clear(views);
    inventory.Fill(samples, views, device => device == id);
    Require(samples[0].LeftX == 0f, $"and rests when it is let go: {samples[0].LeftX}");
    Detach(id);
    // Select taught to pause: Start for the menus, no longer Select; taught to nothing, Select
    foreach (int pause in new[] { 5, 4 })
    {
        id = Attach(0x1234, (ushort)(0x1114 + pause), "Select fixture");
        Map(id, "a:b1,back:b5,leftx:a0,lefty:a1");
        bindings[ControllerProfile.Pause] = new ControlBinding(ControlKind.Button, pause, 0);
        bindings[ControllerProfile.Shield] = new ControlBinding(ControlKind.Button, 7, 0);
        profiles.Save(ControllerSetupDevice.SdlModel(SdlJoystickNative.SDL_JoystickGetDeviceGUID(Index(id)).ToByteArray()), new ControllerProfile { Bindings = bindings });
        IntPtr fnas = SdlJoystickNative.SDL_GameControllerOpen(Index(id));
        Array.Clear(samples);
        samples[0] = new GamepadSample { Connected = true, Buttons = GamepadButtons.Back };
        views[0] = SdlView.From("virtual", 'v', id, 0x1234, 0x1114 + pause);
        inventory.Fill(samples, views, device => device == id);
        Require(samples[0].Unmapped().Buttons == (pause == 5 ? GamepadButtons.Start : GamepadButtons.Back), $"Select with pause on button {pause}: {samples[0].Unmapped().Buttons}");
        SdlJoystickNative.SDL_GameControllerClose(fnas);
        Detach(id);
    }
    Console.WriteLine("TEST PASS handles: FNA takes over, FNA lets go, remap");
}

[DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)]
static extern IntPtr SDL_GameControllerFromInstanceID(int id);

static void ProfileFiles(string file, string first, string second, ControllerProfile profile)
{
    string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)), "damaged-profiles.json");
    File.WriteAllText(path, " \r\n");
    var store = new ControllerProfiles();
    Require(store.Load(path) && store.Find(first) == null, "an empty first-run profile file is usable");
    store.Save(first, profile);
    store.Save(second, profile);
    var json = JsonNode.Parse(File.ReadAllText(path)).AsObject();
    json["invalid"] = "this entry is not a profile";
    File.WriteAllText(path, json.ToJsonString());
    Require(store.Load(path) && store.Find(first)?.Valid == true && store.Find(second)?.Valid == true && store.Find("invalid") == null,
        "a malformed entry must not prevent loading the other profiles");
    store.Save(second, profile);
    Require(store.Load(path) && store.Find(first)?.Valid == true, "saving a remap must preserve the other valid profile");

    string good = File.ReadAllText(path);
    foreach (string corrupt in new[] { "{\"truncated\":", "", "[]" })
    {
        File.WriteAllText(path, corrupt);
        Require(!store.Load(path) && store.Find(first)?.Valid == true && store.Find(second)?.Valid == true,
            "an unreadable replacement must keep the last mapped profiles active");
        ExpectSaveFailure<InvalidOperationException>();
        Require(File.ReadAllText(path) == corrupt, "saving must leave the unreadable original untouched");
    }
    var fresh = new ControllerProfiles();
    Require(!fresh.Load(path) && fresh.Find(first) == null, "starting with an invalid file must load safely");

    File.WriteAllText(path, good);
    FileAttributes attributes = File.GetAttributes(path);
    File.SetAttributes(path, attributes | FileAttributes.ReadOnly);
    try
    {
        Require(store.Load(path) && store.Find(first)?.Valid == true, "a read-only profile file still loads");
        ExpectSaveFailure<UnauthorizedAccessException>();
        Require(store.Find("new") == null && store.Find(second)?.Valid == true && File.ReadAllText(path) == good,
            "a failed save must leave the file and existing profiles unchanged");
    }
    finally
    {
        File.SetAttributes(path, attributes);
    }
    Console.WriteLine("TEST PASS profile files: empty, malformed entry, truncated, invalid root, read-only and preserved profiles");

    void ExpectSaveFailure<T>() where T : Exception
    {
        try { store.Save("new", profile); }
        catch (T) { return; }
        throw new InvalidOperationException($"save should have failed with {typeof(T).Name}");
    }
}
