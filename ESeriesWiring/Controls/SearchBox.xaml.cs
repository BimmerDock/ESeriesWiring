using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ESeriesWiring.Controls;

public partial class SearchBox : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SearchBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(SearchBox),
        new PropertyMetadata(""));

    public SearchBox() => InitializeComponent();

    /// <summary>Enter (next) or Shift+Enter (previous) was pressed.</summary>
    public event Action<int>? Submitted;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public void FocusBox()
    {
        Box.Focus();
        Box.SelectAll();
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Submitted?.Invoke(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
        else if (e.Key == Key.Escape && Text.Length > 0)
            Text = "";
        else
            return;
        e.Handled = true;
    }
}
