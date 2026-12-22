using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.Converters;

public sealed class SyncStatusBrushConverter : IValueConverter
{
    public static readonly SyncStatusBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is FileSyncStatus status)
        {
            return status switch
            {
                FileSyncStatus.InSync => SolidColorBrush.Parse("#22C55E"),
                FileSyncStatus.ModifiedExternally => SolidColorBrush.Parse("#F59E0B"),
                FileSyncStatus.Missing => SolidColorBrush.Parse("#EF4444"),
                FileSyncStatus.Inaccessible => SolidColorBrush.Parse("#EF4444"),
                _ => SolidColorBrush.Parse("#64748B")
            };
        }
        return SolidColorBrush.Parse("#64748B");
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class SyncStatusBgConverter : IValueConverter
{
    public static readonly SyncStatusBgConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is FileSyncStatus status)
        {
            return status switch
            {
                FileSyncStatus.InSync => SolidColorBrush.Parse("#1F22C55E"),
                FileSyncStatus.ModifiedExternally => SolidColorBrush.Parse("#1FF59E0B"),
                FileSyncStatus.Missing => SolidColorBrush.Parse("#1FEF4444"),
                FileSyncStatus.Inaccessible => SolidColorBrush.Parse("#1FEF4444"),
                _ => SolidColorBrush.Parse("#1F64748B")
            };
        }
        return SolidColorBrush.Parse("#1F64748B");
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DiffKindBgConverter : IValueConverter
{
    public static readonly DiffKindBgConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DiffKind kind
            ? kind switch
            {
                DiffKind.Added => SolidColorBrush.Parse("#1C22C55E"),
                DiffKind.Removed => SolidColorBrush.Parse("#1CEF4444"),
                DiffKind.Changed => SolidColorBrush.Parse("#1CF59E0B"),
                _ => Brushes.Transparent
            }
            : Brushes.Transparent;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DiffKindFgConverter : IValueConverter
{
    public static readonly DiffKindFgConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DiffKind kind
            ? kind switch
            {
                DiffKind.Added => SolidColorBrush.Parse("#4ADE80"),
                DiffKind.Removed => SolidColorBrush.Parse("#F87171"),
                DiffKind.Changed => SolidColorBrush.Parse("#FBBF24"),
                _ => SolidColorBrush.Parse("#94A3B8")
            }
            : SolidColorBrush.Parse("#94A3B8");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ToastAccentConverter : IValueConverter
{
    public static readonly ToastAccentConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ToastKind kind
            ? kind switch
            {
                ToastKind.Success => SolidColorBrush.Parse("#22C55E"),
                ToastKind.Warning => SolidColorBrush.Parse("#F59E0B"),
                ToastKind.Error => SolidColorBrush.Parse("#EF4444"),
                _ => SolidColorBrush.Parse("#38BDF8")
            }
            : SolidColorBrush.Parse("#38BDF8");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class SeverityColorConverter : IValueConverter
{
    public static readonly SeverityColorConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ActivitySeverity sev
            ? sev switch
            {
                ActivitySeverity.Success => SolidColorBrush.Parse("#22C55E"),
                ActivitySeverity.Warning => SolidColorBrush.Parse("#F59E0B"),
                ActivitySeverity.Error => SolidColorBrush.Parse("#EF4444"),
                _ => SolidColorBrush.Parse("#38BDF8")
            }
            : SolidColorBrush.Parse("#38BDF8");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StringNotEmptyConverter : IValueConverter
{
    public static readonly StringNotEmptyConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && !string.IsNullOrWhiteSpace(s);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MonogramConverter : IValueConverter
{
    public static readonly MonogramConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s))
        {
            return "G";
        }
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }
        return s.Length >= 2
            ? s[..2].ToUpperInvariant()
            : s[..1].ToUpperInvariant();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BytesFormatterConverter : IValueConverter
{
    public static readonly BytesFormatterConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class LocalTimeConverter : IValueConverter
{
    public static readonly LocalTimeConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTimeOffset dto
            ? dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
