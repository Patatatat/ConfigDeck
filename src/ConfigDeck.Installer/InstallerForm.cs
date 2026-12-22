using System.Diagnostics;
using System.Drawing;

namespace ConfigDeck.Installer;

internal sealed class InstallerForm : Form
{
    private static readonly Color BgCanvas = Color.FromArgb(14, 17, 23);
    private static readonly Color BgCard = Color.FromArgb(22, 27, 34);
    private static readonly Color BorderSubtle = Color.FromArgb(42, 51, 66);
    private static readonly Color Accent = Color.FromArgb(56, 189, 248);
    private static readonly Color AccentText = Color.FromArgb(8, 47, 73);
    private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    private static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
    private static readonly Color Success = Color.FromArgb(34, 197, 94);

    private readonly TextBox _dirBox;
    private readonly Button _browseBtn;
    private readonly CheckBox _startMenuChk;
    private readonly CheckBox _desktopChk;
    private readonly CheckBox _launchChk;
    private readonly ProgressBar _progress;
    private readonly Label _statusLabel;
    private readonly Button _installBtn;
    private readonly Button _cancelBtn;

    private string? _installedExePath;
    private bool _finished;

    public InstallerForm()
    {
        Text = "ConfigDeck Setup";
        Size = new Size(560, 420);
        MinimumSize = new Size(560, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgCanvas;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty); } catch { }

        var title = new Label
        {
            Text = "Install ConfigDeck",
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(28, 22),
            AutoSize = true
        };

        var subtitle = new Label
        {
            Text = $"Version {InstallerEngine.AppVersion}  •  100% Offline  •  No administrator privileges required",
            Font = new Font("Segoe UI", 9f),
            ForeColor = TextSecondary,
            Location = new Point(30, 58),
            AutoSize = true
        };

        var card = new Panel
        {
            Location = new Point(28, 92),
            Size = new Size(490, 200),
            BackColor = BgCard
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderSubtle, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        var dirLabel = new Label
        {
            Text = "Installation Folder",
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Location = new Point(18, 16),
            AutoSize = true
        };

        _dirBox = new TextBox
        {
            Text = InstallerEngine.DefaultInstallDirectory,
            Location = new Point(18, 40),
            Size = new Size(358, 28),
            BackColor = BgCanvas,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        _browseBtn = new Button
        {
            Text = "Browse...",
            Location = new Point(386, 38),
            Size = new Size(86, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(28, 35, 48),
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _browseBtn.FlatAppearance.BorderColor = BorderSubtle;
        _browseBtn.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Choose where to install ConfigDeck",
                SelectedPath = _dirBox.Text
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _dirBox.Text = dlg.SelectedPath;
            }
        };

        _startMenuChk = new CheckBox
        {
            Text = "Create Start Menu shortcut",
            Checked = true,
            ForeColor = TextPrimary,
            Location = new Point(18, 82),
            AutoSize = true
        };

        _desktopChk = new CheckBox
        {
            Text = "Create Desktop shortcut",
            Checked = true,
            ForeColor = TextPrimary,
            Location = new Point(18, 108),
            AutoSize = true
        };

        _launchChk = new CheckBox
        {
            Text = "Launch ConfigDeck when setup finishes",
            Checked = true,
            ForeColor = TextPrimary,
            Location = new Point(18, 134),
            AutoSize = true
        };

        var noteLabel = new Label
        {
            Text = "Your profiles and backups are stored separately in %LOCALAPPDATA%\\ConfigDeck.",
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 8.2f),
            Location = new Point(18, 168),
            AutoSize = true
        };

        card.Controls.AddRange([dirLabel, _dirBox, _browseBtn, _startMenuChk, _desktopChk, _launchChk, noteLabel]);

        _statusLabel = new Label
        {
            Text = "Ready to install.",
            ForeColor = TextSecondary,
            Location = new Point(28, 304),
            Size = new Size(490, 20)
        };

        _progress = new ProgressBar
        {
            Location = new Point(28, 326),
            Size = new Size(490, 12),
            Minimum = 0,
            Maximum = 100
        };

        _cancelBtn = new Button
        {
            Text = "Cancel",
            Location = new Point(318, 348),
            Size = new Size(92, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(28, 35, 48),
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _cancelBtn.FlatAppearance.BorderColor = BorderSubtle;
        _cancelBtn.Click += (_, _) => Close();

        _installBtn = new Button
        {
            Text = "Install",
            Location = new Point(420, 348),
            Size = new Size(98, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Accent,
            ForeColor = AccentText,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _installBtn.FlatAppearance.BorderSize = 0;
        _installBtn.Click += OnInstallClick;

        Controls.AddRange([title, subtitle, card, _statusLabel, _progress, _cancelBtn, _installBtn]);
    }

    private async void OnInstallClick(object? sender, EventArgs e)
    {
        if (_finished)
        {
            if (_launchChk.Checked && !string.IsNullOrEmpty(_installedExePath) && File.Exists(_installedExePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _installedExePath,
                    WorkingDirectory = Path.GetDirectoryName(_installedExePath),
                    UseShellExecute = true
                });
            }
            Close();
            return;
        }

        _installBtn.Enabled = false;
        _cancelBtn.Enabled = false;
        _dirBox.Enabled = false;
        _browseBtn.Enabled = false;
        _startMenuChk.Enabled = false;
        _desktopChk.Enabled = false;

        var reporter = new Progress<(int Percent, string Status)>(p =>
        {
            _progress.Value = Math.Clamp(p.Percent, 0, 100);
            _statusLabel.Text = p.Status;
        });

        try
        {
            _installedExePath = await InstallerEngine.InstallAsync(new InstallOptions
            {
                InstallDirectory = _dirBox.Text,
                CreateStartMenuShortcut = _startMenuChk.Checked,
                CreateDesktopShortcut = _desktopChk.Checked,
                RegisterInWindows = true
            }, reporter);

            _statusLabel.ForeColor = Success;
            _statusLabel.Text = "ConfigDeck was installed successfully.";
            _installBtn.Text = "Finish";
            _installBtn.Enabled = true;
            _finished = true;
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Color.FromArgb(239, 68, 68);
            _statusLabel.Text = $"Installation failed: {ex.Message}";
            _installBtn.Enabled = true;
            _cancelBtn.Enabled = true;
            _dirBox.Enabled = true;
            _browseBtn.Enabled = true;
            _startMenuChk.Enabled = true;
            _desktopChk.Enabled = true;
        }
    }
}
