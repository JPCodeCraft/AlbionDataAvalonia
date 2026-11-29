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

    public static readonly StyledProperty<string> PopOutTextProperty =
        AvaloniaProperty.Register<ActivityMeterView, string>(nameof(PopOutText), "Pop out");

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

    public string PopOutText
    {
        get => GetValue(PopOutTextProperty);
        set => SetValue(PopOutTextProperty, value);
    }

    // Column headers name what the meter shows; columns are outside the visual tree, so the view sets them.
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
        foreach (var column in MeterTable.Columns)
        {
            column.Header = column.Tag switch
            {
                "Amount" => viewModel.AmountHeader,
                "Rate" => viewModel.RateHeader,
                _ => column.Header
            };
            if (column.Tag is "Overheal") column.IsVisible = viewModel.IsHealing;
        }
    }
}
