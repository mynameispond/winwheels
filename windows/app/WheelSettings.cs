using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseWheels;

internal enum MouseBindingMode { PassThrough, Wheel, Action }

internal sealed record MouseBinding(MouseBindingMode Mode = MouseBindingMode.PassThrough, Guid? WheelId = null, MouseAction? Action = null);

internal sealed record WheelDefinition(Guid Id, string Name, MouseAction[] Slots, string? Hotkey = null)
{
    internal static WheelDefinition Empty(string name) => new(Guid.NewGuid(), name,
        Enumerable.Repeat(new MouseAction("none"), WheelGeometry.SlotCount).ToArray());

    internal Shortcut? GetHotkey()
    {
        if (string.IsNullOrWhiteSpace(Hotkey)) { return null; }
        try
        {
            if (Hotkey.Length <= 128 && !Hotkey.Any(char.IsControl)
                && ActionCatalog.ParseKeys(Hotkey) is [var chord] && chord.Key is not (Keys.LWin or Keys.RWin))
            {
                if (!chord.IsNumpad) { return chord; }
                string key = ActionCatalog.FormatKeys([chord with { IsNumpad = false }]);
                throw new InvalidDataException($"{Name}: Use {key} for a wheel hotkey. Windows treats both key locations as the same hotkey.");
            }
        }
        catch (FormatException) { }
        throw new InvalidDataException($"{Name} needs one keyboard shortcut, such as Win+Alt+Z.");
    }

    internal MouseAction? ActionAt(int? slot) => slot is int index && Slots[index].Id != "none" ? Slots[index] : null;
}

internal readonly record struct WheelHotkey(Guid WheelId, string Name, Shortcut Chord);

internal sealed class WheelSettings
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public required WheelDefinition[] Wheels { get; init; }
    public required MouseBinding ButtonFour { get; init; }
    public required MouseBinding ButtonFive { get; init; }

    internal static WheelSettings Defaults() => FromLegacy(new LegacySettings
    {
        ButtonFour = [new("copy"), new("select.all"), new("paste"), new("find"), new("undo"), new("none"), new("redo"), new("none")],
        ButtonFive = [new("volume.up"), new("media.play"), new("media.next"), new("none"), new("volume.down"), new("none"), new("media.previous"), new("volume.mute")],
    });

    internal MouseBinding BindingFor(int button) => button == 4 ? ButtonFour : ButtonFive;

    internal IEnumerable<WheelHotkey> Hotkeys()
    {
        foreach (WheelDefinition wheel in Wheels)
        {
            if (wheel.GetHotkey() is Shortcut chord) { yield return new WheelHotkey(wheel.Id, wheel.Name, chord); }
        }
    }

    internal static WheelSettings Load(string path, string? legacyPath = null)
    {
        using FileStream? current = OpenRead(path);
        WheelSettings settings;
        if (current != null)
        {
            settings = JsonSerializer.Deserialize<WheelSettings>(current, Format)
                ?? throw new InvalidDataException("Expected a MouseWheels settings object.");
        }
        else
        {
            using FileStream? legacy = legacyPath == null ? null : OpenRead(legacyPath);
            settings = legacy == null ? Defaults() : FromLegacy(JsonSerializer.Deserialize<LegacySettings>(legacy, Format)
                ?? throw new InvalidDataException("Expected a MouseWheels settings object."));
        }
        settings.Validate();
        return settings;
    }

    private static FileStream? OpenRead(string path)
    {
        try { return File.OpenRead(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static WheelSettings FromLegacy(LegacySettings data)
    {
        var four = new WheelDefinition(new Guid("00000000-0000-0000-0000-000000000004"), "Editing", data.ButtonFour, data.HotkeyFour);
        var five = new WheelDefinition(new Guid("00000000-0000-0000-0000-000000000005"), "Media", data.ButtonFive, data.HotkeyFive);
        return new WheelSettings
        {
            Wheels = [four, five],
            ButtonFour = new(MouseBindingMode.Wheel, four.Id),
            ButtonFive = new(MouseBindingMode.Wheel, five.Id),
        };
    }

    internal static void Save(string path, WheelSettings settings)
    {
        settings.Validate();
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string staged = Path.Combine(directory, $".mousewheels-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, Format);
                stream.Flush(flushToDisk: true);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(staged)) { File.Delete(staged); }
        }
    }

    internal void Validate()
    {
        if (Wheels == null) { throw new InvalidDataException("Expected a list of wheels."); }
        var ids = new HashSet<Guid>();
        var shortcuts = new Dictionary<Shortcut, string>();
        foreach (WheelDefinition wheel in Wheels)
        {
            if (wheel == null || wheel.Id == Guid.Empty || !ids.Add(wheel.Id))
            {
                throw new InvalidDataException("Every wheel needs a unique identifier.");
            }
            if (string.IsNullOrWhiteSpace(wheel.Name) || wheel.Name.Length > 96 || wheel.Name.Any(char.IsControl))
            {
                throw new InvalidDataException("Give every wheel a name of up to 96 characters without line breaks.");
            }
            if (wheel.GetHotkey() is Shortcut chord && !shortcuts.TryAdd(chord, wheel.Name))
            {
                throw new InvalidDataException($"{wheel.Name} and {shortcuts[chord]} use the same keyboard shortcut.");
            }
            if (wheel.Slots is not { Length: WheelGeometry.SlotCount })
            {
                throw new InvalidDataException($"{wheel.Name} requires eight slots.");
            }
            for (int slot = 0; slot < wheel.Slots.Length; slot++)
            {
                if (!ActionCatalog.TryValidate(wheel.Slots[slot], out string? error))
                {
                    throw new InvalidDataException($"{wheel.Name}, {WheelDirections.Labels[slot]}: {error}");
                }
            }
        }

        ValidateBinding(ButtonFour, 4, ids);
        ValidateBinding(ButtonFive, 5, ids);
    }

    private static void ValidateBinding(MouseBinding? binding, int button, HashSet<Guid> ids)
    {
        switch (binding)
        {
            case { Mode: MouseBindingMode.PassThrough, WheelId: null, Action: null }:
            case { Mode: MouseBindingMode.Wheel, WheelId: Guid id, Action: null } when ids.Contains(id):
                return;
            case { Mode: MouseBindingMode.Action, WheelId: null, Action: { Id: not "none" } action }:
                if (ActionCatalog.TryValidate(action, out string? error)) { return; }
                throw new InvalidDataException($"Button {button}: {error}");
            default:
                throw new InvalidDataException($"Choose a valid binding for Button {button}.");
        }
    }

    private sealed class LegacySettings
    {
        public required MouseAction[] ButtonFour { get; init; }
        public required MouseAction[] ButtonFive { get; init; }
        public string? HotkeyFour { get; init; }
        public string? HotkeyFive { get; init; }
    }
}

internal static class WheelDirections
{
    internal static readonly string[] Labels =
    ["Up", "Up right", "Right", "Down right", "Down", "Down left", "Left", "Up left"];
}
