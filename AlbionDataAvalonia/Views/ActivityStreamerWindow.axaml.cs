using AlbionDataAvalonia.ViewModels;
using Avalonia.Controls;
using System;
using System.ComponentModel;

namespace AlbionDataAvalonia.Views;

public partial class ActivityStreamerWindow : Window
{
    private ActivityStreamerViewModel? viewModel;

    public ActivityStreamerWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null) viewModel.PropertyChanged -= ViewModelPropertyChanged;
        viewModel = DataContext as ActivityStreamerViewModel;
        if (viewModel is null) return;
        viewModel.PropertyChanged += ViewModelPropertyChanged;
        Fit();
    }

    // The one line size is as wide as its text; the others have a fixed width and only their height is automatic.
    private void Fit()
    {
        if (viewModel is null) return;
        Width = viewModel.WindowWidth;
        SizeToContent = viewModel.IsOneLine ? SizeToContent.WidthAndHeight : SizeToContent.Height;
    }

    // Resizing by hand turns off automatic height; changing the size, the label or a section fits the window again.
    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (viewModel is null) return;
        if (args.PropertyName == nameof(ActivityStreamerViewModel.WindowWidth)) Fit();
        else if (args.PropertyName is nameof(ActivityStreamerViewModel.HasSession) or nameof(ActivityStreamerViewModel.ShowChart)
            or nameof(ActivityStreamerViewModel.ShowNothingSelected) or nameof(ActivityStreamerViewModel.HasLabel))
            SizeToContent = viewModel.IsOneLine ? SizeToContent.WidthAndHeight : SizeToContent.Height;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (viewModel is not null) viewModel.PropertyChanged -= ViewModelPropertyChanged;
        base.OnClosed(e);
    }
}
