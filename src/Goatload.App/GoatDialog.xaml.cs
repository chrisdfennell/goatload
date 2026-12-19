using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Goatload.App;

public enum ChoiceLook { Plain, Primary, Danger }

/// <summary>One button of a <see cref="GoatDialog"/>. Default = Enter, Cancel = Esc and the close box.</summary>
public sealed record Choice(string Text, ChoiceLook Look = ChoiceLook.Plain, bool IsDefault = false, bool IsCancel = false);

/// <summary>Goatload's own message box, in the app's theme, instead of the system one.</summary>
public partial class GoatDialog : Window
{
    private int _picked = -1;

    private GoatDialog(string title, string message, string? detail, bool problem, Choice[] choices)
    {
        InitializeComponent();
        WindowLook.Attach(this);
        Title = "Goatload";
        Mark.Data = GoatArt.Mark;
        if (problem) Mark.Fill = (Brush)FindResource("Barn");
        TitleText.Text = title;
        MessageText.Text = message;
        if (!string.IsNullOrWhiteSpace(detail))
        {
            DetailText.Text = detail;
            DetailBox.BorderBrush = (Brush)FindResource(problem ? "Barn" : "Hay");
            DetailBox.Visibility = Visibility.Visible;
        }

        for (var i = 0; i < choices.Length; i++)
        {
            var c = choices[i];
            var index = i;
            var b = new Button
            {
                Content = c.Text,
                IsDefault = c.IsDefault,
                IsCancel = c.IsCancel,
                Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                Style = (Style)FindResource(c.Look switch
                {
                    ChoiceLook.Primary => "PrimaryButton",
                    ChoiceLook.Danger => "DangerButton",
                    _ => "PlainButton",
                }),
            };
            b.Click += (_, _) => { _picked = index; Close(); };
            Buttons.Children.Add(b);
            if (c.IsDefault) Loaded += (_, _) => b.Focus();
        }
    }

    /// <summary>Shows the dialog and returns the index of the chosen button, or -1 when it was closed without one.</summary>
    public static int Ask(Window? owner, string title, string message, string? detail, params Choice[] choices) =>
        Show(owner, title, message, detail, problem: false, choices);

    /// <summary>Something went wrong: barn-red mark, one Close button.</summary>
    public static void Problem(Window? owner, string title, string message, string? detail = null) =>
        Show(owner, title, message, detail, problem: true, [new Choice("Close", ChoiceLook.Primary, IsDefault: true, IsCancel: true)]);

    private static int Show(Window? owner, string title, string message, string? detail, bool problem, Choice[] choices)
    {
        var d = new GoatDialog(title, message, detail, problem, choices);
        if (owner is { IsLoaded: true }) d.Owner = owner;
        else
        {
            d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            d.ShowInTaskbar = true;
            d.Topmost = true;
        }
        d.ShowDialog();
        return d._picked;
    }
}
