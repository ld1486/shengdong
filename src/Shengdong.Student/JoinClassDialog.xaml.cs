using System.Windows;
using System.Windows.Input;
using Shengdong.Client;
using Shengdong.Shared;

namespace Shengdong.Student;

public partial class JoinClassDialog : Window
{
    private bool _busy;

    public JoinClassDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CodeBox.Focus();
    }

    public ClassDto? JoinedClass { get; private set; }

    private async void Join_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var code = CodeBox.Text.Trim().ToUpperInvariant();
        if (code.Length < 4)
        {
            ShowError("请输入有效的班级邀请码。");
            CodeBox.Focus();
            return;
        }

        _busy = true;
        JoinButton.IsEnabled = false;
        JoinButton.Content = "正在加入...";
        HideError();
        try
        {
            JoinedClass = await AppServices.Api.JoinClassAsync(code);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            JoinButton.IsEnabled = true;
            JoinButton.Content = "加入班级";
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

    private void HideError()
    {
        ErrorText.Text = "";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy)
        {
            e.Handled = true;
            Join_Click(sender, new RoutedEventArgs());
        }
        else if (e.Key == Key.Escape && !_busy)
        {
            DialogResult = false;
        }
    }
}
