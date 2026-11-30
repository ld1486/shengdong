using System.Windows;
using System.Windows.Input;
using Shengdong.Client;

namespace Shengdong.Teacher;

public partial class CreateClassDialog : Window
{
    private bool _busy;

    public CreateClassDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("请输入班级名称。");
            NameBox.Focus();
            return;
        }

        if (name.Length > 40)
        {
            ShowError("班级名称不能超过 40 个字符。");
            return;
        }

        _busy = true;
        CreateButton.IsEnabled = false;
        CreateButton.Content = "正在创建...";
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await AppServices.Api.CreateClassAsync(name);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            CreateButton.IsEnabled = true;
            CreateButton.Content = "创建班级";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Create_Click(sender, new RoutedEventArgs());
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }
}
