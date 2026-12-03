using System.IO;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Shengdong.Client;
using Shengdong.Shared;

namespace Shengdong.Teacher;

/// <summary>教师端主窗口的题库：加载、筛选、题目预览与 JSON 导入。</summary>
public partial class MainWindow
{
    private async Task LoadBankAsync(bool force)
    {
        _searchTimer.Stop();
        if (!force && _questions.Count > 0)
        {
            ApplyBankFilter();
            return;
        }

        SetBusy(true, "正在加载题库...");
        try
        {
            _questions = await AppServices.Api.GetQuestionBankAsync();
            BuildBankFilters();
            ApplyBankFilter();
            SetServerState(true, "服务器已连接");
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            AppServices.SignOutLocal();
            OpenLoginWindow();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "题库加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void BuildBankFilters()
    {
        _suppressBankFilter = true;
        try
        {
            var selectedPaper = (PaperFilter.SelectedItem as FilterItem)?.Value ?? "";
            var selectedType = (TypeFilter.SelectedItem as FilterItem)?.Value ?? "";

            var papers = new List<FilterItem> { new("", "全部试卷") };
            papers.AddRange(_questions
                .GroupBy(item => item.PaperId)
                .Select(group => new FilterItem(
                    group.Key,
                    $"{group.First().PaperCode} · {group.First().PaperTitle}")));
            PaperFilter.DisplayMemberPath = "Label";
            PaperFilter.ItemsSource = papers;
            PaperFilter.SelectedItem = papers.FirstOrDefault(item => item.Value == selectedPaper) ?? papers[0];

            var types = new List<FilterItem> { new("", "全部题型") };
            types.AddRange(_questions
                .GroupBy(question => question.Type)
                .Select(group => new FilterItem(group.Key, QuestionTypes.Label(group.Key))));
            TypeFilter.DisplayMemberPath = "Label";
            TypeFilter.ItemsSource = types;
            TypeFilter.SelectedItem = types.FirstOrDefault(item => item.Value == selectedType) ?? types[0];
        }
        finally
        {
            _suppressBankFilter = false;
        }
    }

    private void BankFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressBankFilter)
        {
            ApplyBankFilter();
        }
    }

    private void BankSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressBankFilter || _questions.Count == 0)
        {
            return;
        }

        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void ApplyBankFilter()
    {
        if (_questions.Count == 0)
        {
            _filteredQuestions = new List<QuestionBankItemDto>();
            QuestionGrid.ItemsSource = _filteredQuestions;
            BankCountText.Text = "共 0 道题";
            ShowEmptyPreview("题库为空，请检查服务器是否已导入题目。");
            return;
        }

        var paper = (PaperFilter.SelectedItem as FilterItem)?.Value ?? "";
        var type = (TypeFilter.SelectedItem as FilterItem)?.Value ?? "";
        var search = BankSearchBox.Text.Trim();

        var query = _questions.AsEnumerable();
        if (paper.Length > 0)
        {
            query = query.Where(item => item.PaperId == paper);
        }

        if (type.Length > 0)
        {
            query = query.Where(item => item.Type == type);
        }

        if (search.Length > 0)
        {
            query = query.Where(item =>
                item.DisplayTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.QuestionZh.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.SectionTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.PaperTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Keywords.Any(keyword => keyword.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        _filteredQuestions = query.ToList();
        QuestionGrid.ItemsSource = _filteredQuestions;
        BankCountText.Text = $"共 {_filteredQuestions.Count} 道题";

        if (_filteredQuestions.Count == 0)
        {
            ShowEmptyPreview("没有符合筛选条件的题目。");
            return;
        }

        QuestionGrid.SelectedIndex = 0;
        RenderPreview(_filteredQuestions[0]);
    }

    private void QuestionGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QuestionGrid.SelectedItem is QuestionBankItemDto question)
        {
            RenderPreview(question);
        }
    }

    private void ShowEmptyPreview(string message)
    {
        PreviewPanel.Children.Clear();
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = message,
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void RenderPreview(QuestionBankItemDto question)
    {
        PreviewPanel.Children.Clear();

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(CreatePill(question.TypeLabel, "BrandSoftBrush", "BrandDarkBrush"));
        top.Children.Add(new TextBlock
        {
            Text = $"{question.Points:0.#} 分",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        });
        PreviewPanel.Children.Add(top);

        AddPreviewText(question.PaperCode + " · " + question.PaperTitle, "MutedBrush");
        AddPreviewTitle(question.DisplayTitle);

        if (!string.IsNullOrWhiteSpace(question.ImageUrl))
        {
            PreviewPanel.Children.Add(new Image
            {
                Source = new System.Windows.Media.Imaging.BitmapImage(
                    new Uri(new Uri(AppServices.Api.BaseUrl.TrimEnd('/') + "/"), question.ImageUrl!.TrimStart('/'))),
                MaxHeight = 260,
                Stretch = System.Windows.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 0)
            });
        }
        AddPreviewText(question.SectionTitle, "MutedBrush", new Thickness(0, 4, 0, 0));

        if (!string.IsNullOrWhiteSpace(question.SectionInstruction))
        {
            AddPreviewText(question.SectionInstruction, "MutedBrush", new Thickness(0, 8, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.Question))
        {
            AddPreviewLabel("题目");
            AddPreviewText(question.Question, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.QuestionZh))
        {
            AddPreviewText(question.QuestionZh, "MutedBrush", new Thickness(0, 5, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.Title))
        {
            AddPreviewLabel("标题");
            AddPreviewText(question.Title!, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.Topic))
        {
            AddPreviewLabel("话题");
            AddPreviewText(question.Topic!, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.TopicZh))
        {
            AddPreviewText(question.TopicZh!, "MutedBrush", new Thickness(0, 5, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.ScenarioEn) || !string.IsNullOrWhiteSpace(question.ScenarioZh))
        {
            AddPreviewLabel("情景");
            if (!string.IsNullOrWhiteSpace(question.ScenarioEn))
            {
                AddPreviewSoftBox(question.ScenarioEn!);
            }

            if (!string.IsNullOrWhiteSpace(question.ScenarioZh))
            {
                AddPreviewText(question.ScenarioZh!, "MutedBrush", new Thickness(0, 5, 0, 0));
            }
        }

        if (question.Options.Count > 0)
        {
            AddPreviewLabel("选项");
            var optionsPanel = new StackPanel();
            for (var i = 0; i < question.Options.Count; i++)
            {
                var correct = question.AnswerIndex == i;
                optionsPanel.Children.Add(new Border
                {
                    Background = (Brush)FindResource(correct ? "GreenSoftBrush" : "SurfaceSoftBrush"),
                    BorderBrush = (Brush)FindResource(correct ? "MintBrush" : "LineBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 7),
                    Child = new TextBlock
                    {
                        Text = $"{(char)('A' + i)}. {question.Options[i]}" + (correct ? "    ✓ 正确答案" : ""),
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource(correct ? "GreenBrush" : "InkBrush")
                    }
                });
            }

            PreviewPanel.Children.Add(optionsPanel);
        }

        if (!string.IsNullOrWhiteSpace(question.Script))
        {
            AddPreviewLabel("听力材料");
            AddPreviewSoftBox(question.Script!);
        }

        if (!string.IsNullOrWhiteSpace(question.Passage))
        {
            AddPreviewLabel("朗读原文");
            AddPreviewSoftBox(question.Passage!);
        }

        if (question.Prompts.Count > 0)
        {
            AddPreviewLabel("表达提示");
            foreach (var prompt in question.Prompts)
            {
                AddPreviewText("• " + prompt, "InkBrush", new Thickness(0, 2, 0, 0));
            }
        }

        if (!string.IsNullOrWhiteSpace(question.SampleAnswer))
        {
            AddPreviewLabel("参考答案");
            AddPreviewText(question.SampleAnswer!, "GreenBrush");
        }

        if (question.Keywords.Count > 0)
        {
            AddPreviewLabel("关键词");
            PreviewPanel.Children.Add(CreatePillPanel(question.Keywords));
        }

        if (!string.IsNullOrWhiteSpace(question.Tips))
        {
            AddPreviewLabel("教学提示");
            AddPreviewText(question.Tips!, "MutedBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.Explanation))
        {
            AddPreviewLabel("解析");
            AddPreviewText(question.Explanation!, "MutedBrush");
        }

        AddPreviewText($"题目 ID：{question.Id}", "MutedBrush", new Thickness(0, 16, 0, 0));
    }

    private void AddPreviewTitle(string text)
    {
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
    }

    private void AddPreviewLabel(string text)
    {
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 15, 0, 5)
        });
    }

    private void AddPreviewText(string text, string brushKey, Thickness? margin = null)
    {
        // 只接受画刷资源。历史上这里误传过文字样式名（MutedText / SmallMutedText），
        // 强转 Style -> Brush 会让整页预览在选中题目时抛异常，进而被上层误报成"题库加载失败"。
        // 做一次类型兜底：不是画刷就退回次要文字色，任何情况下都不让预览崩掉。
        var foreground = TryFindResource(brushKey) as Brush ?? (Brush)FindResource("MutedBrush");
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = foreground,
            Margin = margin ?? new Thickness(0, 2, 0, 0)
        });
    }

    private void AddPreviewSoftBox(string text)
    {
        PreviewPanel.Children.Add(new Border
        {
            Background = (Brush)FindResource("SurfaceSoftBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 2, 0, 0),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("InkBrush"),
                LineHeight = 21
            }
        });
    }

    private Border CreatePill(string text, string backgroundKey, string foregroundKey)
    {
        return new Border
        {
            Background = (Brush)FindResource(backgroundKey),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 4, 10, 4),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(foregroundKey)
            }
        };
    }

    private WrapPanel CreatePillPanel(IEnumerable<string> values)
    {
        var panel = new WrapPanel();
        foreach (var value in values)
        {
            var pill = CreatePill(value, "LavSoftBrush", "LavBrush");
            pill.Margin = new Thickness(0, 0, 7, 7);
            panel.Children.Add(pill);
        }

        return panel;
    }

    private async void ImportQuestions_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "选择题库 JSON 文件",
            Filter = "JSON 题库 (*.json)|*.json|所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(dialog.FileName);
            var papers = JsonSerializer.Deserialize<List<PaperSeed>>(json, ApiClient.JsonOptions);
            if (papers == null || papers.Count == 0)
            {
                MessageBox.Show(this, "题库文件为空或格式不正确。", "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "正在导入题库...");
            var result = await AppServices.Api.ImportQuestionsAsync(papers);
            ShowToast(result.Message);
            await LoadBankAsync(true);
        }
        catch (JsonException)
        {
            MessageBox.Show(this, "题库 JSON 格式不正确，需要与服务器 Data/papers.json 相同的结构。",
                "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (ApiException ex)
        {
            MessageBox.Show(this, ex.Message, "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private async void RefreshBank_Click(object sender, RoutedEventArgs e)
    {
        await LoadBankAsync(true);
    }
}
