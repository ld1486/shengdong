using System.Windows;
using Shengdong.Client;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class ClassStudentsWindow : Window
{
    private readonly ClassDto _classroom;

    public ClassStudentsWindow(ClassDto classroom)
    {
        _classroom = classroom;
        InitializeComponent();
        TitleText.Text = classroom.Name;
        SubtitleText.Text = $"授课教师：{classroom.TeacherName}";
        CodeText.Text = $"邀请码 {classroom.JoinCode}";
        Title = $"{classroom.Name} · 班级学生";
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var students = await AppServices.Api.GetClassStudentsAsync(_classroom.Id);
            StudentsGrid.ItemsSource = students;
            CountText.Text = $"共 {students.Count} 名学生";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "加载学生失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_classroom.JoinCode);
            FooterText.Text = "邀请码已复制到剪贴板。";
        }
        catch
        {
            FooterText.Text = $"邀请码：{_classroom.JoinCode}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
