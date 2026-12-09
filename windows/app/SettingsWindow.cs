using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Button = Microsoft.UI.Xaml.Controls.Button;
using ComboBox = Microsoft.UI.Xaml.Controls.ComboBox;
using HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment;
using TextBox = Microsoft.UI.Xaml.Controls.TextBox;

namespace MouseWheels;

internal sealed class SettingsWindow : Window
{
    private const string DirectionArrows = "↑↗→↘↓↙←↖";
    private static readonly ActionOption[] Commands = ActionCatalog.Options.ToArray();
    private static readonly string[] CommandLabels = Commands.Select(option => option.Label).ToArray();

    private readonly SelectorBar pageSelector = new();
    private readonly ComboBox wheelSelector = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Choose a wheel" };
    private readonly Grid wheelPage = new() { RowSpacing = 12 };
    private readonly Grid wheelDetails = new();
    private readonly ScrollViewer mousePage;
    private readonly List<WheelDefinition> wheels;
    private readonly List<ButtonEditor> buttons = [];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly List<SlotEditor> editors = [];
    private readonly Func<WheelSettings, string?> save;
    private readonly ShortcutRecorder recorder;
    private readonly bool editable;
    private readonly Button removeWheel = new() { Content = "Remove wheel" };
    private Guid? editingWheel;
    private TextBox? wheelName;
    private RecordingField? hotkeyField;
    private bool updatingWheels;
    private RecordingField? recordingField;
    private string originalArgument = "";

    internal bool IsRecording => recorder.IsRecording;

    internal SettingsWindow(WheelSettings settings, Func<WheelSettings, string?> save, bool editable)
    {
        this.save = save;
        this.editable = editable;
        wheels = [.. settings.Wheels];
        recorder = new ShortcutRecorder(DispatcherQueue, UpdateRecordingPreview);
        Title = "MouseWheels Settings";
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) { StopRecording(); }
        };
        AppWindow.Changed += (window, args) =>
        {
            if (args.DidVisibilityChange && !window.IsVisible) { StopRecording(); }
        };
        Closed += (_, _) => InterruptRecording();

        var root = (Grid)XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  Background="{ThemeResource ApplicationPageBackgroundThemeBrush}" />
            """);
        root.Padding = new Thickness(24, 20, 24, 20);
        root.RowSpacing = 12;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.GettingFocus += (_, args) => CheckRecordingFocus(args.NewFocusedElement);

        var header = new StackPanel { Spacing = 6 };
        var heading = new TextBlock { Text = "MouseWheels", FontSize = 30, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        header.Children.Add(heading);
        pageSelector.Items.Add(new SelectorBarItem { Text = "Wheels" });
        pageSelector.Items.Add(new SelectorBarItem { Text = "Mouse buttons" });
        AutomationProperties.SetName(pageSelector, "Settings page");
        header.Children.Add(pageSelector);
        root.Children.Add(header);

        var pageHost = new Grid();
        Grid.SetRow(pageHost, 1);
        root.Children.Add(pageHost);
        var wheelToolbar = new Grid { ColumnSpacing = 8 };
        wheelToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        wheelToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        wheelToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AutomationProperties.SetName(wheelSelector, "Wheel set");
        var addWheel = new Button { Content = "New wheel", IsEnabled = editable };
        addWheel.Click += (_, _) => AddWheel();
        removeWheel.Click += (_, _) => RemoveWheel();
        AddCell(wheelToolbar, wheelSelector, 0, 0);
        AddCell(wheelToolbar, addWheel, 1, 0);
        AddCell(wheelToolbar, removeWheel, 2, 0);
        wheelPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        wheelPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        AddCell(wheelPage, wheelToolbar, 0, 0);
        AddCell(wheelPage, wheelDetails, 0, 1);
        mousePage = CreateMousePage(settings);
        pageHost.Children.Add(wheelPage);
        pageHost.Children.Add(mousePage);
        wheelSelector.SelectionChanged += (_, _) =>
        {
            if (updatingWheels) { return; }
            Guid? next = SelectedWheel(wheelSelector);
            if (next == editingWheel) { return; }
            StoreWheel();
            ShowWheelEditor(next);
        };
        Guid? first = wheels.FirstOrDefault()?.Id;
        RefreshWheelChoices(first);
        ShowWheelEditor(first);
        pageSelector.SelectionChanged += (_, _) => ShowSelectedPage();
        pageSelector.SelectedItem = pageSelector.Items[0];
        ShowSelectedPage();

        foreach (var modifiers in new[] { VirtualKeyModifiers.Control, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift })
        {
            var shortcut = new KeyboardAccelerator { Key = VirtualKey.Tab, Modifiers = modifiers };
            shortcut.Invoked += (_, args) =>
            {
                SelectorBarItem next = pageSelector.Items[pageSelector.SelectedItem == pageSelector.Items[0] ? 1 : 0];
                pageSelector.SelectedItem = next;
                next.Focus(FocusState.Keyboard);
                args.Handled = true;
            };
            root.KeyboardAccelerators.Add(shortcut);
        }

        var footer = new StackPanel { Spacing = 8 };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        footer.Children.Add(status);
        var saveButton = new Button
        {
            Content = "Save changes",
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = editable,
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AccentButtonStyle", out var value) && value is Style style)
        {
            saveButton.Style = style;
        }
        AutomationProperties.SetName(saveButton, "Save changes");
        saveButton.Click += (_, _) => SaveWheels();
        footer.Children.Add(saveButton);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;
    }

    internal void SetStatus(string message)
    {
        if (status.Text == message) { return; }

        status.Text = message;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            FrameworkElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void ShowSelectedPage()
    {
        StopRecording();
        bool showWheels = pageSelector.SelectedItem == pageSelector.Items[0];
        wheelPage.Visibility = showWheels ? Visibility.Visible : Visibility.Collapsed;
        mousePage.Visibility = showWheels ? Visibility.Collapsed : Visibility.Visible;
        if (!showWheels)
        {
            StoreWheel();
            RefreshWheelChoices(editingWheel);
        }
    }

    private void StoreWheel()
    {
        StopRecording();
        if (editingWheel is not Guid id || wheelName == null || hotkeyField == null) { return; }
        int index = wheels.FindIndex(wheel => wheel.Id == id);
        if (index >= 0)
        {
            string oldName = wheels[index].Name;
            string name = wheelName.Text.Trim();
            wheels[index] = new WheelDefinition(id, name, editors.Select(editor => editor.Read()).ToArray(), OptionalText(hotkeyField.Input.Text));
            if (name != oldName)
            {
                UpdateChoiceName(wheelSelector, id, name);
                foreach (ButtonEditor editor in buttons) { UpdateChoiceName(editor.Wheel, id, name); }
            }
        }
    }

    private void RefreshWheelChoices(Guid? selected)
    {
        updatingWheels = true;
        try
        {
            FillChoices(wheelSelector, selected);
            foreach (ButtonEditor editor in buttons)
            {
                Guid? binding = SelectedWheel(editor.Wheel) ?? editor.InitialWheel;
                editor.InitialWheel = null;
                FillChoices(editor.Wheel, binding);
                if (binding.HasValue && editor.Wheel.SelectedIndex < 0) { editor.Mode.SelectedIndex = 0; }
            }
        }
        finally { updatingWheels = false; }
    }

    private void FillChoices(ComboBox menu, Guid? selected)
    {
        menu.Items.Clear();
        foreach (WheelDefinition wheel in wheels)
        {
            var item = new ComboBoxItem { Content = ChoiceLabel(wheel.Name), Tag = wheel.Id };
            menu.Items.Add(item);
            if (wheel.Id == selected) { menu.SelectedItem = item; }
        }
    }

    private static void UpdateChoiceName(ComboBox menu, Guid id, string name)
    {
        var item = menu.Items.OfType<ComboBoxItem>().FirstOrDefault(choice => Equals(choice.Tag, id));
        if (item != null) { item.Content = ChoiceLabel(name); }
    }

    private static string ChoiceLabel(string name) => string.IsNullOrWhiteSpace(name) ? "Untitled wheel" : name;

    private static Guid? SelectedWheel(ComboBox menu) => (menu.SelectedItem as ComboBoxItem)?.Tag is Guid id ? id : null;

    private void ShowWheelEditor(Guid? id)
    {
        editingWheel = id;
        editors.Clear();
        wheelDetails.Children.Clear();
        wheelDetails.RowDefinitions.Clear();
        wheelName = null;
        hotkeyField = null;
        WheelDefinition? wheel = wheels.FirstOrDefault(candidate => candidate.Id == id);
        removeWheel.IsEnabled = editable && wheel != null;
        if (wheel == null)
        {
            wheelDetails.Children.Add(new TextBlock { Text = "Create a wheel to assign commands and a keyboard shortcut.", TextWrapping = TextWrapping.Wrap });
            return;
        }

        wheelDetails.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        wheelDetails.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        wheelDetails.RowSpacing = 14;
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        wheelName = NewTextBox("Wheel name", "Wheel name", wheel.Name, 96, editable);
        var input = NewTextBox("Keyboard hotkey (optional)", "Wheel keyboard hotkey", wheel.Hotkey, 128, editable);
        input.PlaceholderText = "Win+Alt+Z";
        var record = new Button { IsEnabled = editable, MinWidth = 76, VerticalAlignment = VerticalAlignment.Bottom };
        hotkeyField = new RecordingField(input, record, true, "wheel");
        ConnectRecording(hotkeyField);
        AddCell(row, wheelName, 0, 0);
        AddCell(row, input, 1, 0);
        AddCell(row, record, 2, 0);
        AddCell(wheelDetails, row, 0, 0);
        AddCell(wheelDetails, CreatePage(wheel.Slots, editable), 0, 1);
    }

    private void AddWheel()
    {
        StoreWheel();
        int number = wheels.Count + 1;
        while (wheels.Any(wheel => wheel.Name == $"Wheel {number}")) { number++; }
        WheelDefinition created = WheelDefinition.Empty($"Wheel {number}");
        wheels.Add(created);
        RefreshWheelChoices(created.Id);
        ShowWheelEditor(created.Id);
        wheelName?.Focus(FocusState.Programmatic);
    }

    private void RemoveWheel()
    {
        StoreWheel();
        int index = wheels.FindIndex(wheel => wheel.Id == editingWheel);
        if (index < 0) { return; }
        wheels.RemoveAt(index);
        Guid? next = wheels.Count == 0 ? null : wheels[Math.Min(index, wheels.Count - 1)].Id;
        RefreshWheelChoices(next);
        ShowWheelEditor(next);
        SetStatus("Wheel removed from this draft. Mouse buttons assigned to it will pass through.");
    }

    private ScrollViewer CreatePage(MouseAction[] slots, bool editable)
    {
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 0, 12, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(125) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var detailsColumn = new ColumnDefinition();
        grid.ColumnDefinitions.Add(detailsColumn);
        for (int row = 0; row <= slots.Length * 2; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        var rowMargin = new Thickness(0, 0, 0, 8);
        AddCell(grid, new TextBlock { Text = "Direction", FontWeight = FontWeights.SemiBold, Margin = rowMargin }, 0, 0);
        AddCell(grid, new TextBlock { Text = "Command", FontWeight = FontWeights.SemiBold, Margin = rowMargin }, 1, 0);
        var detailsHeading = new TextBlock { Text = "Command details", FontWeight = FontWeights.SemiBold, Margin = rowMargin };
        AddCell(grid, detailsHeading, 2, 0);
        var pageEditors = new List<SlotEditor>();
        for (int index = 0; index < slots.Length; index++)
        {
            string direction = WheelDirections.Labels[index];
            MouseAction action = slots[index];
            var label = new TextBlock { Text = $"{DirectionArrows[index]}   {direction}", VerticalAlignment = VerticalAlignment.Center, Margin = rowMargin };
            AutomationProperties.SetName(label, direction);
            var command = new ComboBox
            {
                ItemsSource = CommandLabels,
                SelectedIndex = Array.FindIndex(Commands, option => option.Id == action.Id),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = editable,
                IsTextSearchEnabled = true,
                Margin = rowMargin,
            };
            AutomationProperties.SetName(command, $"{direction} command");
            var argument = new TextBox
            {
                Text = action.Argument,
                MaxLength = 2048,
                IsEnabled = editable,
            };
            AutomationProperties.SetName(argument, $"{direction} command details");
            var recordButton = new Button { IsEnabled = editable, MinWidth = 76 };
            var details = new Grid { ColumnSpacing = 8, Margin = rowMargin };
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            details.Children.Add(argument);
            AddCell(details, recordButton, 1, 0);

            var field = new RecordingField(argument, recordButton, false, direction);
            ConnectRecording(field);
            var presentation = new Grid { ColumnSpacing = 8, Margin = rowMargin };
            presentation.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            presentation.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var name = NewTextBox("Name (optional)", $"{direction} name", action.Name, 96, editable);
            var icon = NewTextBox("Icon (optional)", $"{direction} icon", action.Icon, 32, editable);
            icon.PlaceholderText = "Emoji or symbol";
            AddCell(presentation, name, 0, 0);
            AddCell(presentation, icon, 1, 0);
            Grid.SetColumnSpan(presentation, 2);

            var editor = new SlotEditor(command, field, name, icon, presentation);
            command.SelectionChanged += (_, _) =>
            {
                StopRecording();
                editor.RefreshPrompt();
                RefreshDetails();
            };
            editors.Add(editor);
            pageEditors.Add(editor);
            editor.RefreshPrompt();

            int row = index * 2 + 1;
            AddCell(grid, label, 0, row);
            AddCell(grid, command, 1, row);
            AddCell(grid, details, 2, row);
            AddCell(grid, presentation, 1, row + 1);
            editor.PresentationRow = grid.RowDefinitions[row + 1];
            editor.RefreshPrompt();
        }
        RefreshDetails();

        return new ScrollViewer
        {
            Content = grid,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsTabStop = false,
        };

        void RefreshDetails()
        {
            bool showDetails = pageEditors.Any(editor => editor.HasArgument);
            detailsHeading.Visibility = showDetails ? Visibility.Visible : Visibility.Collapsed;
            detailsColumn.Width = showDetails ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        }
    }

    private ScrollViewer CreateMousePage(WheelSettings settings)
    {
        string[] modes = ["Pass through to Windows", "Open a wheel", "Run a command on release"];
        ActionOption[] directCommands = Commands.Where(option => option.Id != "none").ToArray();
        var layout = new StackPanel { Spacing = 20 };
        foreach (int button in new[] { 4, 5 })
        {
            string title = $"Button {button}";
            MouseBinding binding = settings.BindingFor(button);
            var card = new StackPanel { Spacing = 8 };
            card.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold });
            var mode = new ComboBox { ItemsSource = modes, SelectedIndex = (int)binding.Mode, IsEnabled = editable, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(mode, $"{title} behavior");
            card.Children.Add(mode);
            var wheel = new ComboBox { PlaceholderText = "Choose a wheel", IsEnabled = editable, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(wheel, $"{title} wheel");
            card.Children.Add(wheel);

            var command = new ComboBox
            {
                ItemsSource = directCommands.Select(option => option.Label).ToArray(),
                SelectedIndex = Math.Max(0, Array.FindIndex(directCommands, option => option.Id == (binding.Action?.Id ?? "copy"))),
                IsEnabled = editable, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(command, $"{title} direct command");
            card.Children.Add(command);
            var input = NewTextBox("", $"{title} direct command details", binding.Action?.Argument, 2048, editable);
            var record = new Button { IsEnabled = editable, MinWidth = 76 };
            var field = new RecordingField(input, record, false, title);
            ConnectRecording(field);
            var details = new Grid { ColumnSpacing = 8 };
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            AddCell(details, input, 0, 0);
            AddCell(details, record, 1, 0);
            card.Children.Add(details);
            var editor = new ButtonEditor(mode, wheel, command, input, directCommands) { InitialWheel = binding.WheelId };
            buttons.Add(editor);
            mode.SelectionChanged += (_, _) => RefreshButton();
            command.SelectionChanged += (_, _) => RefreshButton();
            RefreshButton();
            layout.Children.Add(card);

            void RefreshButton()
            {
                StopRecording();
                bool direct = mode.SelectedIndex == (int)MouseBindingMode.Action;
                wheel.Visibility = mode.SelectedIndex == (int)MouseBindingMode.Wheel ? Visibility.Visible : Visibility.Collapsed;
                command.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
                ActionOption option = directCommands[Math.Max(0, command.SelectedIndex)];
                details.Visibility = direct && option.Prompt.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
                record.Visibility = option.Id == "keys" ? Visibility.Visible : Visibility.Collapsed;
                input.PlaceholderText = option.Prompt;
            }
        }
        return new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBox NewTextBox(string header, string accessibleName, string? value, int maxLength, bool editable)
    {
        var box = new TextBox { Header = header, Text = value ?? "", MaxLength = maxLength, IsEnabled = editable };
        AutomationProperties.SetName(box, accessibleName);
        return box;
    }

    private static void AddCell(Grid grid, FrameworkElement cell, int column, int row)
    {
        Grid.SetColumn(cell, column);
        Grid.SetRow(cell, row);
        grid.Children.Add(cell);
    }

    private void ConnectRecording(RecordingField field)
    {
        field.ShowRecording(false);
        field.RecordButton.Click += (_, _) => ToggleRecording(field);
    }

    private void ToggleRecording(RecordingField field)
    {
        if (recordingField == field)
        {
            FinishRecording(keepDraft: true);
            return;
        }

        StopRecording();
        try
        {
            if (!AppWindow.IsVisible || !recorder.TryStart(WinRT.Interop.WindowNative.GetWindowHandle(this)))
            {
                SetStatus(recorder.HasCapturedKeysDown
                    ? "Release the recorded keys before starting again."
                    : "Activate MouseWheels Settings to record keys.");
                return;
            }
        }
        catch (Win32Exception)
        {
            SetStatus("Could not start recording. You can enter a key sequence in the text field.");
            return;
        }

        recordingField = field;
        originalArgument = field.Input.Text;
        field.ShowRecording(true);
        UpdateRecordingPreview();
        field.Input.Focus(FocusState.Programmatic);
    }

    private void CheckRecordingFocus(DependencyObject? target)
    {
        if (recordingField is not { } field) { return; }

        for (DependencyObject? element = target; element != null; element = VisualTreeHelper.GetParent(element))
        {
            if (element == field.Input || element == field.RecordButton) { return; }
        }
        StopRecording();
    }

    private void UpdateRecordingPreview()
    {
        if (recordingField is not { } field) { return; }
        if (!IsRecording)
        {
            StopRecording();
            return;
        }

        field.Input.Text = RecordedText(field);
        SetStatus(field.SingleChord ? "Press one keyboard shortcut. Click Done to keep it or press Escape to cancel."
            : recorder.Chords.Count == ActionCatalog.MaxKeyChords
            ? $"The recording has {ActionCatalog.MaxKeyChords} chords. Click Done to keep it or press Escape to cancel."
            : "Recording key sequence. Click Done to keep it or press Escape to cancel.");
    }

    private string RecordedText(RecordingField field)
    {
        var chords = recorder.Chords;
        if (!field.SingleChord || chords.Count == 0) { return ActionCatalog.FormatKeys(chords); }
        return ActionCatalog.FormatKeys([chords[0] with { IsNumpad = false }]);
    }

    internal void StopRecording() => FinishRecording(keepDraft: false);

    internal void InterruptRecording()
    {
        StopRecording();
        recorder.Interrupt();
    }

    private void FinishRecording(bool keepDraft)
    {
        if (recordingField is not { } field) { return; }

        string sequence = "";
        bool completed = keepDraft && IsRecording && recorder.OwnerIsForeground;
        if (completed) { sequence = RecordedText(field); }
        recorder.Stop();
        recordingField = null;
        field.ShowRecording(false);
        field.Input.Text = sequence.Length > 0 ? sequence : originalArgument;
        originalArgument = "";
        SetStatus(sequence.Length > 0 ? "Key sequence ready. Select Save changes to apply it."
            : completed ? "No key chords recorded." : "Recording canceled.");
    }

    private void SaveWheels()
    {
        StoreWheel();
        var draft = new WheelSettings
        {
            Wheels = [.. wheels],
            ButtonFour = buttons[0].Read(),
            ButtonFive = buttons[1].Read(),
        };
        try
        {
            draft.Validate();
            string? warning = save(draft);
            RefreshWheelChoices(editingWheel);
            SetStatus(warning == null ? "Changes saved." : $"Changes saved. {warning}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus($"Could not save settings. {error.Message}");
        }
    }

    private static string? OptionalText(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private sealed record ButtonEditor(ComboBox Mode, ComboBox Wheel, ComboBox Command, TextBox Argument, ActionOption[] Commands)
    {
        internal Guid? InitialWheel { get; set; }

        internal MouseBinding Read()
        {
            if (Mode.SelectedIndex == (int)MouseBindingMode.Wheel)
            {
                return new MouseBinding(MouseBindingMode.Wheel, SelectedWheel(Wheel));
            }
            if (Mode.SelectedIndex != (int)MouseBindingMode.Action) { return new MouseBinding(); }
            ActionOption option = Commands[Math.Max(0, Command.SelectedIndex)];
            return new MouseBinding(MouseBindingMode.Action, Action: new MouseAction(option.Id, option.Prompt.Length > 0 ? Argument.Text : ""));
        }
    }

    private sealed record SlotEditor(ComboBox Command, RecordingField Field, TextBox Name, TextBox Icon, Grid Presentation)
    {
        private ActionOption? Option => Command.SelectedIndex < 0 ? null : Commands[Command.SelectedIndex];
        internal bool HasArgument => Option is { Prompt.Length: > 0 };
        private bool IsKeySequence => Option?.Id == "keys";
        internal RowDefinition? PresentationRow { get; set; }

        internal void RefreshPrompt()
        {
            string prompt = Option?.Prompt ?? "";
            Field.Input.Visibility = HasArgument ? Visibility.Visible : Visibility.Collapsed;
            Field.RecordButton.Visibility = Presentation.Visibility = IsKeySequence ? Visibility.Visible : Visibility.Collapsed;
            if (PresentationRow != null) { PresentationRow.Height = IsKeySequence ? GridLength.Auto : new GridLength(0); }
            Field.Input.PlaceholderText = prompt;
            AutomationProperties.SetHelpText(Field.Input, prompt);
        }

        internal MouseAction Read() => new(Option?.Id ?? "", HasArgument ? Field.Input.Text : "",
            IsKeySequence ? OptionalText(Name.Text) : null, IsKeySequence ? OptionalText(Icon.Text) : null);
    }

    private sealed record RecordingField(TextBox Input, Button RecordButton, bool SingleChord, string Target)
    {
        internal void ShowRecording(bool recording)
        {
            Input.IsReadOnly = recording;
            RecordButton.Content = recording ? "Done" : "Record";
            string purpose = recording ? "Done recording" : "Record";
            string kind = SingleChord ? "keyboard hotkey" : "key sequence";
            AutomationProperties.SetName(RecordButton, $"{purpose} {kind} for {Target}");
        }
    }
}
