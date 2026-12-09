namespace MouseWheels;

internal readonly record struct WheelIcon(string Text, bool IsPreset);

internal static class WheelIcons
{
    internal static WheelIcon? For(MouseAction action)
    {
        if (action.Id == "keys")
        {
            return string.IsNullOrWhiteSpace(action.Icon) ? null : new WheelIcon(action.Icon, IsPreset: false);
        }

        // Segoe Fluent Icons glyphs are identified by their documented design names.
        string? glyph = action.Id switch
        {
            "copy" => "\uE8C8", // Copy
            "cut" => "\uE8C6", // Cut
            "paste" or "paste.plain" => "\uE77F", // Paste
            "undo" => "\uE7A7", // Undo
            "redo" => "\uE7A6", // Redo
            "select.all" => "\uE8B3", // SelectAll
            "find" => "\uE721", // Search
            "browser.back" => "\uE72B", // Back
            "browser.forward" => "\uE72A", // Forward
            "browser.refresh" => "\uE72C", // Refresh
            "tab.new" => "\uE78B", // NewWindow
            "tab.close" => "\uE89F", // ClosePane
            "tab.reopen" => "\uEF3B", // Replay
            "tab.next" => "\uE761", // PageRight
            "tab.previous" => "\uE760", // PageLeft
            "browser.address" => "\uE71B", // Link
            "media.play" => "\uE768\uE769", // Play and Pause
            "media.stop" => "\uE71A", // Stop
            "media.next" => "\uE893", // Next
            "media.previous" => "\uE892", // Previous
            "volume.up" => "\uE995", // Volume3
            "volume.down" => "\uE993", // Volume1
            "volume.mute" => "\uE74F", // Mute
            "window.switch" => "\uF1CB", // ChromeSwitch
            "window.taskview" => "\uE7C4", // TaskView
            "window.snapleft" => "\uE90C", // DockLeft
            "window.snapright" => "\uE90D", // DockRight
            "window.maximize" => "\uE922", // ChromeMaximize
            "window.minimize" => "\uE921", // ChromeMinimize
            "window.close" => "\uE8BB", // ChromeClose
            "desktop.show" => "\uE7FB", // DeviceMonitorNoPic
            "desktop.next" => "\uE7F9", // DeviceMonitorRightPic
            "desktop.previous" => "\uE7FA", // DeviceMonitorLeftPic
            "desktop.new" => "\uE8A7", // OpenInNewWindow
            "explorer" => "\uE8B7", // Folder
            "screenshot" => "\uF7ED", // WindowSnipping
            "open.file" => "\uE838", // FolderOpen
            "open.url" => "\uE774", // Globe
            _ => null
        };
        return glyph == null ? null : new WheelIcon(glyph, IsPreset: true);
    }
}
