using System.Windows;
using System.Windows.Controls;
using Shengdong.Shared;

namespace Shengdong.Teacher;

/// <summary>教师端主窗口：工作台、班级、作业三块的内容渲染与页面导航。</summary>
public partial class MainWindow
{
    private void BuildClassFilter()
    {
        var selectedId = (HomeworkClassFilter.SelectedItem as ClassDto)?.Id ?? 0;
        var items = new List<ClassDto> { new() { Id = 0, Name = "全部班级" } };
        items.AddRange(_classes);
        _suppressFilter = true;
        HomeworkClassFilter.DisplayMemberPath = "Name";
        HomeworkClassFilter.ItemsSource = items;
        var index = items.FindIndex(item => item.Id == selectedId);
        HomeworkClassFilter.SelectedIndex = index >= 0 ? index : 0;
        _suppressFilter = false;
    }

    private void RenderDashboard()
    {
        StatClasses.Text = _classes.Count.ToString();
        StatStudents.Text = _classes.Sum(item => item.StudentCount).ToString();
        StatHomework.Text = _homework.Count.ToString();
        StatSubmissions.Text = _homework.Sum(item => item.SubmissionCount).ToString();

        var recent = _homework.Take(5).ToList();
        RecentHomeworkList.ItemsSource = recent;
        RecentHomeworkEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var classes = _classes.Take(5).ToList();
        DashboardClassList.ItemsSource = classes;
        DashboardClassEmpty.Visibility = classes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderClasses()
    {
        ClassList.ItemsSource = _classes;
        ClassEmpty.Visibility = _classes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderHomework()
    {
        var selected = HomeworkClassFilter.SelectedItem as ClassDto;
        var list = _homework
            .Where(item => selected == null || selected.Id == 0 || item.ClassId == selected.Id)
            .ToList();
        HomeworkList.ItemsSource = list;
        HomeworkEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressNav || !IsLoaded || sender is not RadioButton radio || radio.Tag is not string page)
        {
            return;
        }

        await ShowPageAsync(page);
    }

    private async Task ShowPageAsync(string page)
    {
        _currentPage = page;
        DashboardPage.Visibility = page == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        ClassesPage.Visibility = page == "classes" ? Visibility.Visible : Visibility.Collapsed;
        HomeworkPage.Visibility = page == "homework" ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPage.Visibility = page == "analysis" ? Visibility.Visible : Visibility.Collapsed;
        BankPage.Visibility = page == "bank" ? Visibility.Visible : Visibility.Collapsed;

        switch (page)
        {
            case "classes":
                PageTitle.Text = "班级管理";
                PageSubtitle.Text = "创建班级后，把邀请码发给学生，学生即可在客户端加入。";
                break;
            case "homework":
                PageTitle.Text = "作业管理";
                PageSubtitle.Text = "查看每份作业的提交进度、学生得分和答卷详情。";
                break;
            case "analysis":
                PageTitle.Text = "学情分析";
                PageSubtitle.Text = "按题目看掌握情况，快速找到需要讲评的薄弱点。";
                BuildAnalysisFilter();
                await LoadAnalysisAsync();
                break;
            case "bank":
                PageTitle.Text = "题库";
                PageSubtitle.Text = "浏览内置模拟卷、新题型与课文同步题库，也可以导入新的题库 JSON。";
                await LoadBankAsync(false);
                break;
            default:
                PageTitle.Text = "工作台";
                PageSubtitle.Text = "查看班级、作业和提交概况。";
                break;
        }
    }

    private async Task NavigateAsync(string page)
    {
        _suppressNav = true;
        DashboardNav.IsChecked = page == "dashboard";
        ClassesNav.IsChecked = page == "classes";
        HomeworkNav.IsChecked = page == "homework";
        BankNav.IsChecked = page == "bank";
        _suppressNav = false;
        await ShowPageAsync(page);
    }

    private async void GoClasses_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("classes");
    }

    private async void GoHomework_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("homework");
    }

    private async void GoBank_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("bank");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage == "bank")
        {
            await LoadBankAsync(true);
        }
        else
        {
            await LoadCoreAsync();
            if (_currentPage == "analysis")
            {
                await LoadAnalysisAsync();
            }

            ShowToast("已刷新");
        }
    }

    private void HomeworkClassFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressFilter)
        {
            RenderHomework();
        }
    }

    private async void CreateClass_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new CreateClassDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await LoadCoreAsync();
            ShowToast("班级已创建");
        }
    }

    private void ViewClassStudents_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not ClassDto classroom)
        {
            return;
        }

        new ClassStudentsWindow(classroom) { Owner = this }.ShowDialog();
    }

    private void CopyClassCode_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not ClassDto classroom)
        {
            return;
        }

        try
        {
            Clipboard.SetText(classroom.JoinCode);
            ShowToast($"邀请码 {classroom.JoinCode} 已复制");
        }
        catch
        {
            ShowToast($"邀请码：{classroom.JoinCode}");
        }
    }

    private async void CreateHomework_Click(object sender, RoutedEventArgs e)
    {
        await OpenHomeworkDialogAsync(null);
    }

    private async void AssignToClass_Click(object sender, RoutedEventArgs e)
    {
        var classId = (sender as Button)?.DataContext is ClassDto classroom ? classroom.Id : (int?)null;
        await OpenHomeworkDialogAsync(classId);
    }

    private async Task OpenHomeworkDialogAsync(int? classId)
    {
        if (_busy)
        {
            return;
        }

        if (_classes.Count == 0)
        {
            MessageBox.Show(this, "请先创建班级，再布置作业。", "声动 · 教师端", MessageBoxButton.OK, MessageBoxImage.Information);
            await NavigateAsync("classes");
            return;
        }

        var dialog = new CreateHomeworkDialog(_classes, classId) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await LoadCoreAsync();
            ShowToast("作业已布置");
        }
    }

    private void ViewSubmissions_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not HomeworkSummaryDto homework)
        {
            return;
        }

        new HomeworkSubmissionsWindow(homework) { Owner = this }.ShowDialog();
    }
}
