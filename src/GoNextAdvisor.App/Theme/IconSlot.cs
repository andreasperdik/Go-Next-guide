using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

/// <summary>
/// An item, weapon or stat as the trainer shows it: the game's icon in a dark slot with a frame in
/// the color of its rarity. Give it a name, and it finds the rest. Without an icon it shows letters.
/// </summary>
public sealed class IconSlot : Border
{
    public static readonly StyledProperty<string?> OfProperty = AvaloniaProperty.Register<IconSlot, string?>(nameof(Of));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<IconSlot, double>(nameof(Size), 40);
    public static readonly StyledProperty<bool> IsWeaponProperty = AvaloniaProperty.Register<IconSlot, bool>(nameof(IsWeapon));
    public static readonly StyledProperty<bool> DimProperty = AvaloniaProperty.Register<IconSlot, bool>(nameof(Dim));

    public static readonly StyledProperty<IBrush?> FrameProperty = AvaloniaProperty.Register<IconSlot, IBrush?>(nameof(Frame));

    private const double RoomForWholeName = 56;
    private static readonly IBrush Slot = Brush("#1C1614"), Neutral = Brush("#7A6658"), Text = Brush("#F3E7CF");
    private static readonly Lazy<Dictionary<string, List<Thing>>> Things = new(() =>
    {
        var known = Knowledge.Load();
        // An item comes before a weapon of the same name, which today is only Snowball.
        return known.Items.Values.Concat(known.Weapons.Values).GroupBy(t => GameIcons.Normalize(t.Name)).ToDictionary(g => g.Key, g => g.ToList());
    });
    private static readonly Lazy<Dictionary<string, string>> Originals = new(() =>
    {
        var weapons = Things.Value.Values.SelectMany(t => t).Where(t => t.Kind == ThingKind.Weapon).ToList();
        return weapons.Where(w => w.VariantOf is not null).ToDictionary(w => w.Name, w => weapons.First(o => o.Key == w.VariantOf).Name);
    });

    /// <summary>The name of an item, a weapon or variant, or a stat, as the game writes it.</summary>
    public string? Of { get => GetValue(OfProperty); set => SetValue(OfProperty, value); }
    /// <summary>Width and height.</summary>
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    /// <summary>Set it for a weapon, because an item can have the same name, as with Snowball.</summary>
    public bool IsWeapon { get => GetValue(IsWeaponProperty); set => SetValue(IsWeaponProperty, value); }
    /// <summary>Fades what the player doesn't have.</summary>
    public bool Dim { get => GetValue(DimProperty); set => SetValue(DimProperty, value); }

    /// <summary>The color of the frame, if it isn't the item's rarity, such as for a level-up card.</summary>
    public IBrush? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }

    public IconSlot()
    {
        (Background, BorderThickness, VerticalAlignment) = (Slot, new Thickness(2), Avalonia.Layout.VerticalAlignment.Center);
        ClipToBounds = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        GameIcons.Loaded += Fill;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        GameIcons.Loaded -= Fill;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OfProperty || change.Property == SizeProperty || change.Property == IsWeaponProperty || change.Property == DimProperty || change.Property == FrameProperty) Fill();
    }

    private void Fill()
    {
        (Width, Height) = (Size, Size);
        var name = Of ?? "";
        var thing = Things.Value.GetValueOrDefault(GameIcons.Normalize(name)) is { } same ? same.Find(t => t.Kind == ThingKind.Weapon == IsWeapon) ?? same[0] : null;
        BorderBrush = Frame is { } frame ? frame : thing is { Kind: ThingKind.Item } item ? Brush(Tiers.Colours[item.Tier]) : Neutral;
        var icon = thing switch
        {
            null => GameIcons.Find(IconKind.Stat, name),
            { Kind: ThingKind.Item } => GameIcons.Find(IconKind.Item, name),
            _ => GameIcons.Find(IconKind.Weapon, name) ?? (Originals.Value.TryGetValue(thing.Name, out var original) ? GameIcons.Find(IconKind.Weapon, original) : null),
        };
        Child = icon is null ? Letters(name) : Picture(icon);
        Child.Opacity = Dim ? 0.35 : 1;
    }

    private Image Picture(Bitmap icon)
    {
        // Small icons grow by a whole number, so that every pixel stays a square of the same size.
        var (room, width) = (Size - 4, icon.PixelSize.Width);
        var scale = width <= room ? Math.Floor(room / width) : room / width;
        var image = new Image { Source = icon, Width = width * scale, Height = icon.PixelSize.Height * scale };
        RenderOptions.SetBitmapInterpolationMode(image, scale >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
        return image;
    }

    private TextBlock Letters(string name)
    {
        var whole = Size >= RoomForWholeName;
        var words = name.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToList();
        var text = whole ? name : words.Count == 1 ? words[0][..Math.Min(2, words[0].Length)] : string.Concat(words.Take(3).Select(w => char.ToUpperInvariant(w[0])));
        return new TextBlock
        {
            Text = text, FontSize = whole ? 11 : Math.Max(10, Size * 0.36), Foreground = Text, TextAlignment = TextAlignment.Center, TextWrapping = whole ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
    }

    private static IBrush Brush(string color) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(color));
}
