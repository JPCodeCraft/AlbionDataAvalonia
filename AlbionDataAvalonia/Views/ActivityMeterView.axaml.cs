using AlbionDataAvalonia.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using System.ComponentModel;
using System.Windows.Input;

namespace AlbionDataAvalonia.Views;

public partial class ActivityMeterView : UserControl
{
    public static readonly StyledProperty<ICommand?> PopOutCommandProperty =
        AvaloniaProperty.Register<ActivityMeterView, ICommand?>(nameof(PopOutCommand));

    public static readonly StyledProperty<string?> PopOutTextProperty =
        AvaloniaProperty.Register<ActivityMeterView, string?>(nameof(PopOutText));

    private ActivityMeterViewModel? viewModel;

    public ActivityMeterView()
    {
        InitializeComponent();
    }

    /// <summary>Opens or closes the meter window; the page owns that window.</summary>
    public ICommand? PopOutCommand
    {
        get => GetValue(PopOutCommandProperty);
        set => SetValue(PopOutCommandProperty, value);
    }

    public string? PopOutText
    {
        get => GetValue(PopOutTextProperty);
        set => SetValue(PopOutTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PopOutCommandProperty)
        {
            PopOutButton.Command = PopOutCommand;
            PopOutButton.IsVisible = PopOutCommand is not null;
        }
        else if (change.Property == PopOutTextProperty) PopOutButton.Content = PopOutText ?? "Pop out";
    }

    // Column headers name what the meter shows; they are not in the visual tree, so the view sets them.
    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unsubscribe();
        if (((ILogical)this).IsAttachedToLogicalTree) Subscribe();
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        Subscribe();
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        Unsubscribe();
        base.OnDetachedFromLogicalTree(e);
    }

    private void Subscribe()
    {
        Unsubscribe();
        viewModel = DataContext as ActivityMeterViewModel;
        if (viewModel is not null) viewModel.PropertyChanged += ViewModelPropertyChanged;
        ApplyHeaders();
    }

    private void Unsubscribe()
    {
        if (viewModel is not null) viewModel.PropertyChanged -= ViewModelPropertyChanged;
        viewModel = null;
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ActivityMeterViewModel.AmountHeader) or nameof(ActivityMeterViewModel.RateHeader)) ApplyHeaders();
    }

    private void ApplyHeaders()
    {
        if (viewModel is null) return;
        MeterTable.Columns[3].Header = viewModel.AmountHeader;
        MeterTable.Columns[4].Header = viewModel.RateHeader;
    }
}
