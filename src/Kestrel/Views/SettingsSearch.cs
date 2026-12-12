using Kestrel.Design;

namespace Kestrel.Views;

/// Settings' search box: every group's sections at once, with only the rows that match what was typed.
public sealed partial class SettingsView
{
    private sealed record SectionText(string? Header, string? Footer, Control[] Rows);

    private string _query = "";
    private TextBox? _search;
    private bool Searching => _query.Trim().Length > 0;

    private Control SearchBox()
    {
        if (_search == null)
        {
            _search = new TextBox { Watermark = "Search settings", Margin = new Thickness(4, 0) };
            _search.TextChanged += (_, _) =>
            {
                var text = _search.Text ?? "";
                if (text == _query) return;
                _query = text;
                // After the box has finished with the key: the page is built again around it, and it keeps the cursor.
                Dispatcher.UIThread.Post(() =>
                {
                    if (_detail != null) return;
                    var caret = _search.CaretIndex;
                    _focus = 0;
                    Build();
                    _scroll.Offset = default;
                    _search.Focus();
                    _search.CaretIndex = caret;
                });
            };
        }
        // The page built again while typing (a controller plugged in, games found): the box keeps the keyboard.
        if (_search.IsFocused) Dispatcher.UIThread.Post(() => { if (_detail == null) _search.Focus(); });
        (_search.Parent as Panel)?.Children.Remove(_search);
        return _search;
    }

    /// Puts the cursor in the search box (Ctrl+F), with `text` typed for the test script.
    public void FocusSearch(string? text = null)
    {
        if (_detail != null || _search == null) return;
        _search.Focus();
        if (text != null) _search.Text = text;
        else _search.SelectAll();
    }

    private static string Plain(string? text) => (text ?? "").ToLowerInvariant().Replace("colour", "color");

    /// Keeps the rows whose name (with their section's) has every word; a section found only by its description is kept whole.
    private void FilterSettings(StackPanel form)
    {
        var words = Plain(_query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string text) => words.All(text.Contains);
        var found = new List<Control>();
        var byDescription = new List<Control>();
        foreach (var child in form.Children.ToList())
        {
            if (child.Tag is not SectionText section) { if (child != _search) form.Children.Remove(child); continue; }
            var header = Plain(section.Header);
            var rows = section.Rows.Where(row => row.Tag is string title && Has(Plain(title) + " " + header)).ToList();
            if (rows.Count > 0)
            {
                found.Add(child);
                foreach (var row in section.Rows.Except(rows)) row.IsVisible = false;
                // The lines between rows: only between two that are shown.
                if (section.Rows[0].Parent is Panel card)
                {
                    var any = false;
                    for (var i = 0; i < section.Rows.Length; i++)
                    {
                        if (i > 0) card.Children[i * 2 - 1].IsVisible = any && section.Rows[i].IsVisible;
                        any |= section.Rows[i].IsVisible;
                    }
                }
            }
            else if (Has(header + " " + Plain(section.Footer))) byDescription.Add(child);
            else form.Children.Remove(child);
        }
        // Found by name first, then by description.
        foreach (var child in byDescription) { form.Children.Remove(child); form.Children.Add(child); }
        if (found.Count + byDescription.Count == 0)
            form.Children.Add(KTheme.Body("No setting matches. Try another word, or clear the search to see the groups.", 14, opacity: 0.6).Pad(16, 20, 16, 20));
        // The controller moves through what's shown, in its order.
        var order = form.Children.Where(c => c.Tag is SectionText).SelectMany(c => ((SectionText)c.Tag!).Rows).Where(r => r.IsVisible).ToList();
        var shown = _focusables.Where(f => order.Contains(f.ring)).OrderBy(f => order.IndexOf(f.ring)).ToList();
        _focusables.Clear();
        _focusables.AddRange(shown);
    }
}
