using System.Collections;
using System.Diagnostics;
using Avalonia.Media.Immutable;

namespace De.Hochstaetter.HomeAutomationClient.Converters;

#if DEBUG
public class DoNothingConverter : ConverterBase
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value;
    }
}
#endif

public class BoolInverter : ConverterBase
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? !b : null;
    }

    public override object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? !b : null;
    }
}

public abstract class Null2AnythingBase<T> : ConverterBase
{
    public T? Null { get; set; }
    public T? NotNull { get; set; }

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is null ? Null : NotNull;
    }
}

public class Null2ColorMap : Null2AnythingBase<IReadOnlyList<ColorThreshold>>;

public class Null2Double : Null2AnythingBase<double>;

public class Null2Bool : Null2AnythingBase<bool>
{
    public Null2Bool()
    {
        Null = false;
        NotNull = true;
    }
}

public abstract class Any2AnythingBase<T> : ConverterBase
{
    public T? Any { get; set; }
    public T? Empty { get; set; }

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ICollection { Count: > 1 } ? Any : Empty;
    }
}

public class Any2String : Any2AnythingBase<string>;

public class Any2Thickness : Any2AnythingBase<Thickness>;

public abstract class Bool2AnythingBase<T> : ConverterBase
{
    public T? True { get; set; }
    public T? False { get; set; }
    public T? Null { get; set; }

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? b ? True : False : Null;
    }
}

public class Bool2Bool : Bool2AnythingBase<bool>
{
    public Bool2Bool()
    {
        True = false;
        False = true;
        Null = true;
    }

    public override object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? b == True ? False : True : Null;
    }
}

public class Bool2Opacity : Bool2Double
{
    public Bool2Opacity()
    {
        True = 1.0;
        False = 0.5;
        Null = 0.5;
    }

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        Debug.Print(value?.ToString());
        return base.Convert(value, targetType, parameter, culture);
    }
}

public class Bool2Double : Bool2AnythingBase<double>;

public class Bool2String : Bool2AnythingBase<string>;

public class DateConverter : ConverterBase
{
    public string StringFormat { get; set; } = "G";
    public bool UseUtc { get; set; } = false;
    public bool UseCurrentCulture { get; set; } = true;

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is not DateTime date
            ? null
            : (UseUtc
                ? date.ToUniversalTime()
                : date.ToLocalTime()).ToString(StringFormat, UseCurrentCulture ? CultureInfo.CurrentCulture : culture);
    }

    public override object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var effectiveCulture = UseCurrentCulture ? CultureInfo.CurrentCulture : culture;

        return DateTime.TryParse
        (
            value is IConvertible convertible ? convertible.ToString(effectiveCulture) : value?.ToString(),
            effectiveCulture,
            UseUtc ? DateTimeStyles.AssumeUniversal : DateTimeStyles.AssumeLocal,
            out var date
        )
            ? date
            : value;
    }
}

/// <summary>
/// True when the value equals the converter parameter - <c>IsSelected="{Binding Mode, Converter={co:IsEqual},
/// ConverterParameter={x:Static t:SomeEnum.Member}}"</c> - so an enum state can drive one control per member
/// without a converter class per enum.
/// </summary>
public class IsEqual : ConverterBase
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value != null && value.Equals(parameter);
}

/// <summary>
/// True while nothing says otherwise, for an <c>IsVisible</c> with more than one reason to be false: a group the
/// user switched off, and a reading that makes everything in it meaningless. Each value arrives as a bool, from
/// the property itself or from a converter on the binding that produces it.
/// </summary>
/// <remarks>
/// Not <c>All(value is true)</c>: a binding that has not produced anything yet hands in
/// <see cref="AvaloniaProperty.UnsetValue"/>, and a value that is not there is not a no. Only a real
/// <c>false</c> hides anything, so a group is never taken away while the first update is on its way.
/// </remarks>
public class AllTrue : MultiConverterBase
{
    public override object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) => values.All(value => value is not false);
}

public class ToUpper : ConverterBase
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value?.ToString()?.ToUpper(CultureInfo.CurrentCulture);
}

public class NullToAnything<T> : ConverterBase
{
    public virtual T? Null { get; set; }
    public virtual T? NotNull { get; set; }
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is null ? Null : NotNull;
}

public class NullToBool : NullToAnything<bool>
{
    public override bool NotNull { get; set; } = true;
    public override bool Null { get; set; } = false;
}

public class ColorConverter : ConverterBase
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var targetColor = value is HaColor color ? Color.FromUInt32(color) : Colors.Transparent;

        return true switch
        {
            _ when targetType.IsAssignableFrom(typeof(Color)) => targetColor,
            _ when targetType.IsAssignableFrom(typeof(ISolidColorBrush)) => new ImmutableSolidColorBrush(targetColor),
            _ when targetType.IsAssignableFrom(typeof(IImmutableSolidColorBrush)) => new ImmutableSolidColorBrush(targetColor),
            _ when targetType.IsAssignableFrom(typeof(ImmutableSolidColorBrush)) => new ImmutableSolidColorBrush(targetColor),
            _ when targetType.IsAssignableFrom(typeof(SolidColorBrush)) => new SolidColorBrush(targetColor),
            _ => throw new InvalidCastException($"Cannot convert {typeof(HaColor)} to {targetType.Name}"),
        };
    }

    public override object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            HaColor c => c,
            Color c => (HaColor)c.ToUInt32(),
            ISolidColorBrush b => (HaColor)b.Color.ToUInt32(),
            _ => throw new InvalidCastException($"Cannot convert {value?.GetType().Name} to {typeof(HaColor)}"),
        };
    }
}

/// <summary>
/// Lets a long network address wrap between its groups rather than inside one: puts a zero-width space after every
/// colon, which is a line break opportunity and draws nothing. An IPv6 address does not fit the width of a small
/// card in one line, and without a break opportunity of its own the text would be cut in the middle of a group.
/// </summary>
public class WrapAddress : ConverterBase
{
    private const string BreakOpportunity = "\u200B";

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string address ? address.Replace(":", ":" + BreakOpportunity, StringComparison.Ordinal) : value;
    }
}
