using AlbionDataAvalonia.Items.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using System;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.Items;

/// <summary>
/// Spell icons for <see cref="Image"/> controls (<c>items:LazySpellImage.SpellUniqueName</c>), the way
/// <see cref="LazyItemImage"/> gives item icons. A spell without an icon leaves the image empty.
/// </summary>
public sealed class LazySpellImage
{
    public static readonly AttachedProperty<string?> SpellUniqueNameProperty =
        AvaloniaProperty.RegisterAttached<LazySpellImage, Image, string?>("SpellUniqueName");

    private static ItemImageService? imageService;

    static LazySpellImage()
    {
        SpellUniqueNameProperty.Changed.AddClassHandler<Image>((image, _) => Load(image));
    }

    private LazySpellImage()
    {
    }

    public static void Configure(ItemImageService service)
    {
        imageService = service;
    }

    public static string? GetSpellUniqueName(Image image) => image.GetValue(SpellUniqueNameProperty);

    public static void SetSpellUniqueName(Image image, string? value) => image.SetValue(SpellUniqueNameProperty, value);

    // Recycled rows set a new name; an icon that arrives after that is dropped.
    private static void Load(Image image)
    {
        image.Source = null;
        var name = GetSpellUniqueName(image);
        if (imageService is not { } service || string.IsNullOrWhiteSpace(name)) return;
        var icon = service.GetSpellImageAsync(name);
        if (icon.IsCompletedSuccessfully)
        {
            image.Source = icon.Result;
            return;
        }

        icon.ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            if (task.IsCompletedSuccessfully && string.Equals(GetSpellUniqueName(image), name, StringComparison.Ordinal))
                image.Source = task.Result;
        }), TaskScheduler.Default);
    }
}
