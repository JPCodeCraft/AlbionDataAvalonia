using AlbionDataAvalonia.Hotkeys;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using System;

namespace AlbionDataAvalonia.Views.Controls;

/// <summary>
/// A button that shows a hotkey. Pressing it waits for the new keys; Esc, another click or leaving the button or its
/// window keeps the old ones, and keys that can't be a hotkey are ignored.
/// </summary>
public class HotkeyButton : Button
{
    public static readonly StyledProperty<Hotkey?> HotkeyProperty =
        AvaloniaProperty.Register<HotkeyButton, Hotkey?>(nameof(Hotkey), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsRecordingProperty =
        AvaloniaProperty.Register<HotkeyButton, bool>(nameof(IsRecording), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> EmptyTextProperty =
        AvaloniaProperty.Register<HotkeyButton, string?>(nameof(EmptyText));

    public static readonly StyledProperty<string?> RecordingTextProperty =
        AvaloniaProperty.Register<HotkeyButton, string?>(nameof(RecordingText));

    // The window whose focus the button watches while it waits.
    private Window? window;

    protected override Type StyleKeyOverride => typeof(Button);

    public Hotkey? Hotkey
    {
        get => GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public bool IsRecording
    {
        get => GetValue(IsRecordingProperty);
        set => SetValue(IsRecordingProperty, value);
    }

    /// <summary>Shown while no hotkey is set.</summary>
    public string? EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>Shown while the button waits for the keys.</summary>
    public string? RecordingText
    {
        get => GetValue(RecordingTextProperty);
        set => SetValue(RecordingTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HotkeyProperty || change.Property == IsRecordingProperty
            || change.Property == EmptyTextProperty || change.Property == RecordingTextProperty)
        {
            Content = IsRecording ? RecordingText : Hotkey?.ToString() ?? EmptyText;
        }

        if (change.Property != IsRecordingProperty) return;
        if (window is not null) window.Deactivated -= OnWindowDeactivated;
        window = IsRecording ? TopLevel.GetTopLevel(this) as Window : null;
        if (window is not null) window.Deactivated += OnWindowDeactivated;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => SetCurrentValue(IsRecordingProperty, false);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetCurrentValue(IsRecordingProperty, false);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnClick()
    {
        base.OnClick();
        SetCurrentValue(IsRecordingProperty, !IsRecording);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            SetCurrentValue(IsRecordingProperty, false);
        }
        else if (Hotkey.From(e.KeyModifiers, e.Key, e.PhysicalKey) is { } hotkey)
        {
            SetCurrentValue(HotkeyProperty, hotkey);
            SetCurrentValue(IsRecordingProperty, false);
        }
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        SetCurrentValue(IsRecordingProperty, false);
    }
}
