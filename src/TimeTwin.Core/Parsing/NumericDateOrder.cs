using System.Globalization;

namespace TimeTwin.Core.Parsing;

/// <summary>The order of the parts in a numeric date such as <c>12/11</c>.</summary>
public enum NumericDateOrder
{
    /// <summary>Use the order from the OS locale.</summary>
    Auto,

    /// <summary>Month first, for example US <c>12/11</c> is December 11.</summary>
    MonthDay,

    /// <summary>Day first, for example <c>12/11</c> is 12 November.</summary>
    DayMonth,
}

public static class NumericDateOrderExtensions
{
    /// <summary>Resolves <see cref="NumericDateOrder.Auto"/> from a culture.</summary>
    public static NumericDateOrder Resolve(this NumericDateOrder order, CultureInfo culture)
    {
        if (order != NumericDateOrder.Auto)
        {
            return order;
        }

        var pattern = culture.DateTimeFormat.ShortDatePattern;
        var dayIndex = pattern.IndexOf('d', StringComparison.Ordinal);
        var monthIndex = pattern.IndexOf('M', StringComparison.Ordinal);
        return dayIndex >= 0 && monthIndex >= 0 && dayIndex < monthIndex
            ? NumericDateOrder.DayMonth
            : NumericDateOrder.MonthDay;
    }
}
