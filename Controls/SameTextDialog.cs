using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using KillerPDF.Services;

namespace KillerPDF;

// Fork (jensen0915/KillerPDF): shown before a redacted copy is made when text under a mark also appears
// somewhere else, such as the same ID number on page 5. The ticked ones are marked as well.
internal sealed class SameTextDialog : Window
{
    private readonly List<(CheckBox Box, RedactionJob.SameText Item)> _rows = [];

    /// <summary>True once the user chose to go on. The window fades out, so DialogResult is not reliable.</summary>
    internal bool Confirmed { get; private set; }
    internal IReadOnlyList<RedactionJob.SameText> Chosen => [.. _rows.Where(row => row.Box.IsChecked == true).Select(row => row.Item)];

    internal SameTextDialog(Window owner, IReadOnlyList<RedactionJob.SameText> items)
    {
        Title = L("Str_Redact_SameTitle");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        DialogChrome.Configure(this, owner);

        var body = new StackPanel { Margin = new Thickness(20, 6, 20, 16) };
        var message = new TextBlock
        {
            Text = L("Str_Redact_SameMessage"), FontFamily = UiKit.UiFont, FontSize = 14,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        };
        message.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        body.Children.Add(message);

        var list = new StackPanel();
        foreach (RedactionJob.SameText item in items)
        {
            CheckBox box = UiKit.CheckBox(string.Format(L("Str_Redact_SameItem"), Shorten(item.Text),
                RedactionJob.PageList(item.Places.Select(place => place.PageIndex))));
            box.IsChecked = true;
            box.Margin = new Thickness(0, 0, 0, 8);
            _rows.Add((box, item));
            list.Children.Add(box);
        }
        body.Children.Add(new ScrollViewer
        {
            Content = list, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var cancel = UiKit.Make(L("Str_Btn_Cancel"), accent: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();
        var next = UiKit.Make(L("Str_Redact_SameContinue"), accent: true);
        next.IsDefault = true;
        next.Click += (_, _) => { Confirmed = true; Close(); };
        body.Children.Add(UiKit.ButtonRow(cancel, next));
        Content = DialogChrome.Frame(this, owner, Title, Close, body);
    }

    private static string Shorten(string text) => text.Length <= 30 ? text : text[..29] + "…";

    private static string L(string key) => Application.Current?.TryFindResource(key) as string ?? key;
}
