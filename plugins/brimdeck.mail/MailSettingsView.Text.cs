using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
namespace BrimDeck.Mail;
internal sealed partial class MailSettingsView
{
    private static string MailRelative(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromMinutes(1)) return Loc.T("刚刚", "Just now");
        if (age < TimeSpan.FromHours(1)) return Loc.T($"{(int)age.TotalMinutes} 分钟前", $"{(int)age.TotalMinutes} min ago");
        var local = time.ToLocalTime();
        if (local.Date == now.ToLocalTime().Date) return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == now.ToLocalTime().Date.AddDays(-1)) return Loc.T("昨天 ", "Yesterday ") + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private FrameworkElement SyncSteps(params string[] steps)
    {
        var list = new Grid();
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        list.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < steps.Length; i++)
        {
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var number = TextLine(i + 1 + ".", 12.5, TextSecondary);
            var text = TextLine(steps[i], 12.5, TextPrimary); text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 19;
            number.Margin = text.Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0); number.LineHeight = 19;
            Grid.SetRow(number, i); Grid.SetRow(text, i); Grid.SetColumn(text, 1);
            list.Children.Add(number); list.Children.Add(text);
        }
        return list;
    }

}
