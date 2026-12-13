namespace De.Hochstaetter.HomeAutomationClient.Controls;

public abstract class DeviceControlBase : UserControl
{
    public static readonly StyledProperty<object?> DeviceKeyProperty = AvaloniaProperty.Register<DeviceControlBase, object?>(nameof(DeviceKey));
   
    public static readonly StyledProperty<IBrush?> InnerRunningProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(InnerRunning));
    public static readonly StyledProperty<IBrush?> InnerFaultProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(InnerFault));
    public static readonly StyledProperty<IBrush?> InnerWarningProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(InnerWarning));
    public static readonly StyledProperty<IBrush?> InnerStartupProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(InnerStartup));
    public static readonly StyledProperty<IBrush?> InnerOtherProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(InnerOther));

    public static readonly StyledProperty<IBrush?> OuterRunningProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(OuterRunning));
    public static readonly StyledProperty<IBrush?> OuterFaultProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(OuterFault));
    public static readonly StyledProperty<IBrush?> OuterWarningProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(OuterWarning));
    public static readonly StyledProperty<IBrush?> OuterStartupProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(OuterStartup));
    public static readonly StyledProperty<IBrush?> OuterOtherProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(OuterOther));

    public static readonly StyledProperty<IBrush?> LcdBackgroundProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(LcdBackground));
    public static readonly StyledProperty<IBrush?> CleaningBackgroundProperty = AvaloniaProperty.Register<DeviceControlBase, IBrush?>(nameof(CleaningBackground));
    
    public object? DeviceKey
    {
        get => GetValue(DeviceKeyProperty);
        set => SetValue(DeviceKeyProperty, value);
    }

    public IBrush? CleaningBackground
    {
        get => GetValue(CleaningBackgroundProperty);
        set => SetValue(CleaningBackgroundProperty, value);
    }

    public IBrush? InnerRunning
    {
        get => GetValue(InnerRunningProperty);
        set => SetValue(InnerRunningProperty, value);
    }

    public IBrush? InnerFault
    {
        get => GetValue(InnerFaultProperty);
        set => SetValue(InnerFaultProperty, value);
    }

    public IBrush? InnerWarning
    {
        get => GetValue(InnerWarningProperty);
        set => SetValue(InnerWarningProperty, value);
    }

    public IBrush? InnerStartup
    {
        get => GetValue(InnerStartupProperty);
        set => SetValue(InnerStartupProperty, value);
    }

    public IBrush? InnerOther
    {
        get => GetValue(InnerOtherProperty);
        set => SetValue(InnerOtherProperty, value);
    }

    public IBrush? OuterRunning
    {
        get => GetValue(OuterRunningProperty);
        set => SetValue(OuterRunningProperty, value);
    }

    public IBrush? OuterFault
    {
        get => GetValue(OuterFaultProperty);
        set => SetValue(OuterFaultProperty, value);
    }

    public IBrush? OuterWarning
    {
        get => GetValue(OuterWarningProperty);
        set => SetValue(OuterWarningProperty, value);
    }

    public IBrush? OuterStartup
    {
        get => GetValue(OuterStartupProperty);
        set => SetValue(OuterStartupProperty, value);
    }

    public IBrush? OuterOther
    {
        get => GetValue(OuterOtherProperty);
        set => SetValue(OuterOtherProperty, value);
    }

    public IBrush? LcdBackground
    {
        get => GetValue(LcdBackgroundProperty);
        set => SetValue(LcdBackgroundProperty, value);
    }
    
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        switch (e.Property.Name)
        {
            case nameof(OuterFault):
            case nameof(OuterRunning):
            case nameof(OuterOther):
            case nameof(OuterStartup):
            case nameof(OuterWarning):
            case nameof(CleaningBackground):
                ChangeOuter();
                break;
            
            case nameof(InnerFault):
            case nameof(InnerRunning):
            case nameof(InnerOther):
            case nameof(InnerStartup):
            case nameof(InnerWarning):
            case nameof(LcdBackground):
                ChangeInner();
                break;
        }
    }

    protected abstract void ChangeInner();
    protected abstract void ChangeOuter();

    /// <summary>
    /// For a card whose device takes the server's values with <c>CopyFrom</c>: lets go of the device the card showed
    /// and follows the one it shows now, so that the frame and the panel are painted again - on the UI thread - whenever
    /// the device has taken new values. <c>CopyFrom</c> announces them all at once with an empty property name, and that
    /// is the only notification this answers. Call it when the property that holds the device changes.
    /// </summary>
    protected void FollowDevice(AvaloniaPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged oldDevice)
        {
            oldDevice.PropertyChanged -= OnFollowedDevicePropertyChanged;
        }

        if (e.NewValue is INotifyPropertyChanged newDevice)
        {
            newDevice.PropertyChanged += OnFollowedDevicePropertyChanged;
            OnFollowedDevicePropertyChanged(newDevice, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private void OnFollowedDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == string.Empty)
        {
            Dispatcher.UIThread.InvokeAsync(() =>
            {
                ChangeOuter();
                ChangeInner();
            });
        }
    }
}