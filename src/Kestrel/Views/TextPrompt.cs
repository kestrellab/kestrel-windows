using System.Threading.Tasks;
using Avalonia.Input;
using Kestrel.Design;

namespace Kestrel.Views;

/// A small dialog asking for one or more lines of text: a collection's name, or a game's year, genre and players.
/// Enter confirms, Escape cancels; null when cancelled.
public static class TextPrompt
{
    public static async Task<string?> AskAsync(Window owner, string title, string label, string initial = "")
    {
        var answers = await AskAsync(owner, title, new[] { (label, initial) });
        return answers?[0];
    }

    /// A yes-or-no question with its own button names; true for yes.
    public static async Task<bool> ConfirmAsync(Window owner, string title, string message, string yes, string no)
    {
        var answer = false;
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22), MaxWidth = 440 };
        form.Children.Add(KTheme.Display(title, 18, FontWeight.SemiBold));
        form.Children.Add(KTheme.Body(message, 13.5, opacity: 0.8).With(t => t.TextWrapping = TextWrapping.Wrap));
        var dialog = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(KTheme.Graphite),
        };
        var ok = new Button { Content = yes, IsDefault = true, MinWidth = 110 };
        var cancel = new Button { Content = no, IsCancel = true, MinWidth = 90 };
        ok.Click += (_, _) => { answer = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { cancel, ok } });
        AnswerPad(dialog, form, owner, ok);
        dialog.Opened += (_, _) => ok.Focus();
        await dialog.ShowDialog(owner);
        return answer;
    }

    /// The dialog at TV mode's size, and its controls reached with a controller; B cancels.
    private static void AnswerPad(Window dialog, Control form, Window owner, Control first)
    {
        dialog.Content = TvScale.Dialog(form, owner);
        var walk = new PadWalk(() => form);
        Kestrel.Controller.ControllerManager.Current?.Push("prompt", command =>
        {
            if (command is Kestrel.Controller.PadCommand.back or Kestrel.Controller.PadCommand.menu) dialog.Close();
            else walk.Handle(command);
        }, capturesMenu: true, modal: true);
        dialog.Opened += (_, _) => walk.Start(first);
        dialog.Closed += (_, _) =>
        {
            walk.Clear();
            Kestrel.Controller.ControllerManager.Current?.Pop("prompt");
            PadKeyboard.DialogClosed();
        };
    }

    public static async Task<string[]?> AskAsync(Window owner, string title, (string label, string initial)[] fields)
    {
        string[]? result = null;
        var boxes = fields.Select(f => new TextBox { Text = f.initial, MinWidth = 320 }).ToArray();
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22) };
        form.Children.Add(KTheme.Display(title, 18, FontWeight.SemiBold));
        for (var i = 0; i < fields.Length; i++)
        {
            form.Children.Add(KTheme.Body(fields[i].label, 13, opacity: 0.7));
            form.Children.Add(boxes[i]);
        }
        var dialog = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(KTheme.Graphite),
        };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        ok.Click += (_, _) => { result = boxes.Select(b => b.Text ?? "").ToArray(); dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { cancel, ok } });
        // Several fields: the on-screen keyboard's Done goes back to the form, and OK finishes it.
        if (boxes.Length > 1) foreach (var box in boxes) box.Tag = "field";
        AnswerPad(dialog, form, owner, boxes[0]);
        dialog.Opened += (_, _) => { boxes[0].SelectAll(); boxes[0].Focus(); };
        await dialog.ShowDialog(owner);
        return result;
    }
}
