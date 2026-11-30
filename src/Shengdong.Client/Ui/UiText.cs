using System.Globalization;
using System.Windows.Data;
using System.Windows;

namespace Shengdong.Client.Ui;

public static class UiText
{
    public static string TypeLabel(string? type)
    {
        return type switch
        {
            "choice" => "听后选择",
            "short" => "听后回答",
            "read" => "朗读短文",
            "situational" => "情景问答",
            "topic" => "话题表达",
            _ => type ?? ""
        };
    }

    public static string TypeGlyph(string? type)
    {
        return type switch
        {
            "choice" => "\uE8D6",
            "short" => "\uE720",
            "read" => "\uE8A5",
            "situational" => "\uE8BD",
            "topic" => "\uE8F2",
            _ => "\uE8A5"
        };
    }

    public static string RoleLabel(string? role)
    {
        return role == "teacher" ? "教师" : role == "student" ? "学生" : "用户";
    }

    public static string FormatDateTime(DateTime value)
    {
        return value.Kind == DateTimeKind.Unspecified
            ? value.ToString("yyyy-MM-dd HH:mm")
            : value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }

    public static string FormatShortDate(DateTime value)
    {
        return value.Kind == DateTimeKind.Unspecified
            ? value.ToString("M月d日 HH:mm")
            : value.ToLocalTime().ToString("M月d日 HH:mm");
    }

    public static string FormatDue(DateTime value)
    {
        var local = value.Kind == DateTimeKind.Unspecified ? value : value.ToLocalTime();
        return local.ToString("M月d日 HH:mm");
    }

    public static string Initial(string? name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length == 0 ? "声" : trimmed[..1];
    }

    public static string Percent(double value)
    {
        return $"{value:0.#}%";
    }

    public static string Score(double score, double max)
    {
        return $"{score:0.#} / {max:0.#}";
    }

    public static string Greeting()
    {
        var hour = DateTime.Now.Hour;
        return hour switch
        {
            < 6 => "夜深了",
            < 11 => "早上好",
            < 14 => "中午好",
            < 18 => "下午好",
            _ => "晚上好"
        };
    }
}

public sealed class LocalDateTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DateTime date ? UiText.FormatDateTime(date) : "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class ShortDateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DateTime date ? UiText.FormatShortDate(date) : "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class PercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is double number ? $"{number:0.#}%" : "0%";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var visible = value != null;
        if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase))
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasText = !string.IsNullOrWhiteSpace(value as string);
        if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase))
        {
            hasText = !hasText;
        }

        return hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool flag && !flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class InitialConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return UiText.Initial(value as string);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class SubmissionStatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool submitted && submitted ? "已提交" : "未提交";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class YesNoConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool flag && flag ? "是" : "否";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
