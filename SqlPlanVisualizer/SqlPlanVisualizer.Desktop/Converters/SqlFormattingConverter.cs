using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.Converters;

/// <summary>A kötött SQL-t csak megjelenítéshez formázza; a forrásértékbe nem ír vissza.</summary>
public sealed class SqlFormattingConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string sql
        ? SqlDisplayFormatter.Format(sql)
        : string.Empty;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}
