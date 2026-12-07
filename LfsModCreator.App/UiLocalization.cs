using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LfsModCreator.Core;

namespace LfsModCreator.App;

internal static class UiLocalization
{
    public static string Language { get; private set; } = "pt-BR";
    public static void SetLanguage(string language)
    {
        Language = UiLanguages.IsSupported(language) ? UiLanguages.Supported.First(x => x.Code.Equals(language, StringComparison.OrdinalIgnoreCase)).Code : "en";
        Application.Current.Resources["CurrentUiLanguage"] = Language;
        foreach (Window window in Application.Current.Windows) Apply(window);
    }

    public static string Text(string value) => UiLanguages.Translate(Language, value);

    public static void Apply(Window window)
    {
        window.Title = Text(window.Title);
        var seen = new HashSet<DependencyObject>();
        void Visit(DependencyObject item)
        {
            if (!seen.Add(item)) return;
            if (item is TextBlock text && !BindingOperations.IsDataBound(text,TextBlock.TextProperty)) text.Text = Text(text.Text);
            if (item is HeaderedContentControl headered && headered.Header is string header && !BindingOperations.IsDataBound(headered,HeaderedContentControl.HeaderProperty)) headered.Header = Text(header);
            if (item is ContentControl content && content.Content is string value && !BindingOperations.IsDataBound(content,ContentControl.ContentProperty)) content.Content = Text(value);
            if (item is DataGrid grid) foreach (var column in grid.Columns) if (column.Header is string columnHeader) column.Header = Text(columnHeader);
            foreach (var child in LogicalTreeHelper.GetChildren(item)) if (child is DependencyObject logicalChild) Visit(logicalChild);
            if (item is Visual or System.Windows.Media.Media3D.Visual3D)
                for (var index = 0; index < VisualTreeHelper.GetChildrenCount(item); index++) Visit(VisualTreeHelper.GetChild(item, index));
        }
        Visit(window);
    }
}

public sealed class LocalizationTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => UiLocalization.Text(value?.ToString() ?? string.Empty);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
