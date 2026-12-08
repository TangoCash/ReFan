using System.Windows;

namespace Refan.App.Views;

public partial class InputDialog : Window
{
    public InputDialog(string title, string value)
    {
        InitializeComponent();
        Title = title;
        Input.Text = value;
        Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
    }

    public string Value => Input.Text;

    private void Ok(object sender, RoutedEventArgs e) => DialogResult = true;
}
