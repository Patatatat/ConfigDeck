using System.Drawing;

namespace ConfigDeck.Installer;

internal sealed class UninstallerForm : Form
{
    private static readonly Color BgCanvas = Color.FromArgb(14, 17, 23);
    private static readonly Color BgCard = Color.FromArgb(22, 27, 34);
    private static readonly Color BorderSubtle = Color.FromArgb(42, 51, 66);
    private static readonly Color Danger = Color.FromArgb(239, 68, 68);
    private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    private static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
    private static readonly Color Success = Color.FromArgb(34, 197, 94);

    private readonly ProgressBar _progress;
    private readonly Label _statusLabel;
    private readonly Button _uninstallBtn;
    private readonly Button _cancelBtn;
    private readonly string _installDir;
    private bool _finished;

    public UninstallerForm(string installDir)
    {
        _installDir = installDir;
        Text = "Uninstall ConfigDeck";
        Size = new Size(520, 310);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgCanvas;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty); } catch { }

        var title = new Label
        {
            Text = "Uninstall ConfigDeck",
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(26, 20),
            AutoSize = true
        };

        var card = new Panel
        {
            Location = new Point(26, 62),
            Size = new Size(452, 118),
            BackColor = BgCard
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderSubtle, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        var body = new Label
        {
            Text = "This will remove the ConfigDeck program files, shortcuts, and Windows Installed Apps entry.\n\n" +
                   "Your original game configuration files and saved profiles/backups in %LOCALAPPDATA%\\ConfigDeck will NOT be deleted.",
            ForeColor = TextSecondary,
            Location = new Point(16, 16),
            Size = new Size(420, 86)
        };
        card.Controls.Add(body);

        _statusLabel = new Label
        {
            Text = $"Location: {_installDir}",
            ForeColor = TextSecondary,
            Location = new Point(26, 192),
            Size = new Size(452, 20)
        };

        _progress = new ProgressBar
        {
            Location = new Point(26, 214),
            Size = new Size(452, 12)
        };

        _cancelBtn = new Button
        {
            Text = "Cancel",
            Location = new Point(272, 236),
            Size = new Size(92, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(28, 35, 48),
            ForeColor = TextPrimary
        };
        _cancelBtn.FlatAppearance.BorderColor = BorderSubtle;
        _cancelBtn.Click += (_, _) => Close();

        _uninstallBtn = new Button
        {
            Text = "Uninstall",
            Location = new Point(376, 236),
            Size = new Size(102, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Danger,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _uninstallBtn.FlatAppearance.BorderSize = 0;
        _uninstallBtn.Click += OnUninstallClick;

        Controls.AddRange([title, card, _statusLabel, _progress, _cancelBtn, _uninstallBtn]);
    }

    private async void OnUninstallClick(object? sender, EventArgs e)
    {
        if (_finished)
        {
            Close();
            return;
        }

        _uninstallBtn.Enabled = false;
        _cancelBtn.Enabled = false;

        var reporter = new Progress<(int Percent, string Status)>(p =>
        {
            _progress.Value = Math.Clamp(p.Percent, 0, 100);
            _statusLabel.Text = p.Status;
        });

        try
        {
            await InstallerEngine.UninstallAsync(new UninstallOptions
            {
                InstallDirectory = _installDir,
                RemoveRegistryEntry = true
            }, reporter);

            _statusLabel.ForeColor = Success;
            _uninstallBtn.Text = "Close";
            _uninstallBtn.BackColor = Color.FromArgb(56, 189, 248);
            _uninstallBtn.ForeColor = Color.FromArgb(8, 47, 73);
            _uninstallBtn.Enabled = true;
            _finished = true;
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Danger;
            _statusLabel.Text = $"Uninstall failed: {ex.Message}";
            _uninstallBtn.Enabled = true;
            _cancelBtn.Enabled = true;
        }
    }
}
