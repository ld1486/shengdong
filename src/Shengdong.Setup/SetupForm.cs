using System.Diagnostics;

namespace Shengdong.Setup;

internal sealed class SetupForm : Form
{
    private readonly TextBox _pathBox;
    private readonly CheckBox _desktopBox;
    private readonly Button _installButton;
    private readonly Button _cancelButton;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private bool _installed;
    private string _target = "";

    public SetupForm(string defaultTarget)
    {
        var role = Program.Role;
        var bundle = Program.IsBundle;
        Text = bundle ? "声动 · 安装程序" : $"声动 · {role}安装程序";
        ClientSize = new Size(540, 382);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;

        try
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // 没有图标时使用系统默认图标。
        }

        var logo = new PictureBox
        {
            Location = new Point(28, 26),
            Size = new Size(64, 64),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = Icon?.ToBitmap()
        };
        Controls.Add(logo);

        Controls.Add(new Label
        {
            Text = "声动",
            Location = new Point(108, 22),
            Size = new Size(360, 36),
            Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold),
            ForeColor = Color.FromArgb(27, 35, 64)
        });
        Controls.Add(new Label
        {
            Text = bundle ? $"英语听说练习 · 安装程序  v{Program.Version}" : $"英语听说练习 · {role}  v{Program.Version}",
            Location = new Point(111, 60),
            Size = new Size(360, 22),
            ForeColor = Color.FromArgb(125, 133, 152)
        });

        Controls.Add(new Label
        {
            Text = "安装位置",
            Location = new Point(28, 112),
            Size = new Size(200, 20),
            ForeColor = Color.FromArgb(125, 133, 152)
        });

        _pathBox = new TextBox
        {
            Location = new Point(28, 136),
            Size = new Size(386, 30),
            Text = defaultTarget,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(_pathBox);

        var browse = new Button
        {
            Text = "浏览...",
            Location = new Point(424, 135),
            Size = new Size(88, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(251, 250, 247),
            ForeColor = Color.FromArgb(27, 35, 64)
        };
        browse.FlatAppearance.BorderColor = Color.FromArgb(232, 231, 225);
        browse.Click += Browse_Click;
        Controls.Add(browse);

        _desktopBox = new CheckBox
        {
            Text = "在桌面创建快捷方式",
            Location = new Point(28, 182),
            Size = new Size(300, 24),
            Checked = true
        };
        Controls.Add(_desktopBox);

        var description = role switch
        {
            "服务端" => "安装内容：服务端。运行前需要 ASP.NET Core Runtime 10。",
            "教师端" => "安装内容：教师端。运行前需要 .NET 10 Desktop Runtime。",
            "学生端" => "安装内容：学生端。运行前需要 .NET 10 Desktop Runtime。",
            _ => "安装内容包括服务端、教师端、学生端和手机端入口说明。\n运行前需要安装 .NET 10 运行时（客户端 Desktop / 服务端 ASP.NET Core）。"
        };

        _status = new Label
        {
            Text = description,
            Location = new Point(28, 214),
            Size = new Size(484, 48),
            ForeColor = Color.FromArgb(125, 133, 152)
        };
        Controls.Add(_status);

        _progress = new ProgressBar
        {
            Location = new Point(28, 264),
            Size = new Size(484, 8),
            Minimum = 0,
            Maximum = 100,
            Visible = false
        };
        Controls.Add(_progress);

        _installButton = MakeButton("开始安装", Color.FromArgb(75, 70, 222), Color.White);
        _installButton.Location = new Point(28, 292);
        _installButton.Size = new Size(232, 44);
        _installButton.Click += Install_Click;
        Controls.Add(_installButton);

        _cancelButton = MakeButton("取消", Color.FromArgb(251, 250, 247), Color.FromArgb(27, 35, 64));
        _cancelButton.Location = new Point(280, 292);
        _cancelButton.Size = new Size(232, 44);
        _cancelButton.FlatAppearance.BorderColor = Color.FromArgb(232, 231, 225);
        _cancelButton.Click += (_, _) => Close();
        Controls.Add(_cancelButton);

        Controls.Add(new Label
        {
            Text = bundle
                ? "安装完成后可从桌面或开始菜单启动；手机端地址见安装目录下的使用说明。"
                : "安装完成后可从桌面或开始菜单启动。",
            Location = new Point(28, 348),
            Size = new Size(484, 20),
            ForeColor = Color.FromArgb(125, 133, 152),
            Font = new Font("Microsoft YaHei UI", 8F)
        });
    }

    private static Button MakeButton(string text, Color background, Color foreground)
    {
        var button = new Button
        {
            Text = text,
            BackColor = background,
            ForeColor = foreground,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private void Browse_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择声动的安装位置",
            SelectedPath = _pathBox.Text,
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _pathBox.Text = dialog.SelectedPath;
        }
    }

    private async void Install_Click(object? sender, EventArgs e)
    {
        if (_installed)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", _target) { UseShellExecute = true });
            }
            catch
            {
                // 打开目录失败不影响已完成的安装。
            }

            Close();
            return;
        }

        var target = _pathBox.Text.Trim();
        if (target.Length == 0)
        {
            MessageBox.Show(this, "请选择安装位置。", "声动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            Directory.CreateDirectory(target);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法创建安装目录：" + ex.Message, "声动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetBusy(true);
        var progress = new Progress<int>(value =>
        {
            _progress.Value = Math.Clamp(value, 0, 100);
            _status.Text = value >= 100
                ? "安装完成。"
                : value >= 82
                    ? "正在创建快捷方式..."
                    : "正在解压文件...";
        });

        try
        {
            await Task.Run(() => Installer.Install(target, progress, _desktopBox.Checked));
            _target = target;
            _installed = true;
            _status.Text = $"安装完成，已安装到 {target}。";
            _installButton.Text = "打开安装目录";
            _cancelButton.Text = "完成";
            _cancelButton.Enabled = true;
            _progress.Value = 100;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "安装失败：" + ex.Message, "声动", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _pathBox.Enabled = !busy;
        _desktopBox.Enabled = !busy;
        _installButton.Enabled = !busy;
        _cancelButton.Enabled = !busy;
        _progress.Visible = busy;
        if (busy)
        {
            _progress.Value = 0;
            _status.Text = "正在准备安装...";
            _installButton.Text = "正在安装...";
        }
    }
}
