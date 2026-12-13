using De.Hochstaetter.Fronius.Models;

namespace De.Hochstaetter.HomeAutomationClient.Controls;

/// <summary>The dashboard card of a FRITZ!Box itself: its name and the public addresses of its internet connection.</summary>
public partial class FritzBoxRouterControl : DeviceControlBase
{
    public static readonly StyledProperty<FritzBoxRouter?> DeviceProperty = AvaloniaProperty.Register<FritzBoxRouterControl, FritzBoxRouter?>(nameof(Device));

    public FritzBoxRouter? Device
    {
        get => GetValue(DeviceProperty);
        set => SetValue(DeviceProperty, value);
    }

    public FritzBoxRouterControl()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.Property == DeviceProperty)
        {
            FollowDevice(e);
        }
    }

    protected override void ChangeInner()
    {
        // The card has no inner border.
    }

    /// <summary>The frame says whether the box answered the last time the server asked it.</summary>
    protected override void ChangeOuter()
    {
        BackgroundProvider.Background = Device is { IsPresent: true } ? OuterRunning : OuterFault;
    }
}
