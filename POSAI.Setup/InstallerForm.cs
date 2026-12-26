using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace POSAI.Setup
{
    public class InstallerForm : Form
    {
        private Label titleLabel = null!;
        private Label subtitleLabel = null!;
        private Panel headerSeparator = null!;

        private Panel configPanel = null!;
        private Label pathLabel = null!;
        private TextBox pathTextBox = null!;
        private Button browseButton = null!;
        private Label shortcutHeaderLabel = null!;
        private CheckBox chkDesktop = null!;
        private CheckBox chkStartMenu = null!;
        private CheckBox chkLaunch = null!;

        private Panel progressPanel = null!;
        private Label statusLabel = null!;
        private ProgressBar progressBar = null!;
        private Label subStatusLabel = null!;

        private Panel footerPanel = null!;
        private Button btnCancel = null!;
        private Button btnInstall = null!;

        private bool isInstalling = false;
        private bool isCompleted = false;
        private bool _isSilent = false;

        public InstallerForm(bool silent = false, string? targetDir = null)
        {
            _isSilent = silent;
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                pathTextBox.Text = targetDir;
            }
            if (silent)
            {
                this.WindowState = FormWindowState.Minimized;
                this.ShowInTaskbar = false;
                this.Shown += async (s, e) =>
                {
                    await Task.Delay(1000); // Allow previous POSAI.exe process to exit cleanly
                    BtnInstall_Click(this, EventArgs.Empty);
                };
            }
        }

        private void InitializeComponent()
        {
            this.Text = "POSAI Pharmacy Setup Wizard";
            this.ClientSize = new Size(640, 420);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.BackColor = Color.FromArgb(25, 26, 31);
            this.ForeColor = Color.White;
            this.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular, GraphicsUnit.Point);

            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                using (var iconStream = assembly.GetManifestResourceStream("POSAI.Setup.logo.ico"))
                {
                    if (iconStream != null) this.Icon = new Icon(iconStream);
                }
            }
            catch { }

            // --- Header ---
            titleLabel = new Label
            {
                Text = "POSAI Pharmacy POS",
                Font = new Font("Segoe UI", 18F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.White,
                Location = new Point(24, 20),
                AutoSize = true
            };

            subtitleLabel = new Label
            {
                Text = "Setup & Installation Wizard",
                Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(172, 172, 172),
                Location = new Point(25, 54),
                AutoSize = true
            };

            headerSeparator = new Panel
            {
                BackColor = Color.FromArgb(51, 54, 61),
                Location = new Point(24, 82),
                Size = new Size(592, 1)
            };

            // --- Configuration Panel ---
            configPanel = new Panel
            {
                Location = new Point(24, 95),
                Size = new Size(592, 240)
            };

            pathLabel = new Label
            {
                Text = "Installation Location:",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(0, 5),
                AutoSize = true
            };

            pathTextBox = new TextBox
            {
                Text = @"C:\POSAI",
                BackColor = Color.FromArgb(34, 37, 42),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(0, 32),
                Size = new Size(470, 29),
                Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point)
            };

            browseButton = new Button
            {
                Text = "Browse...",
                BackColor = Color.FromArgb(51, 54, 61),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(482, 31),
                Size = new Size(110, 31),
                Cursor = Cursors.Hand
            };
            browseButton.FlatAppearance.BorderSize = 0;
            browseButton.Click += BrowseButton_Click;

            shortcutHeaderLabel = new Label
            {
                Text = "Options & Shortcuts:",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(0, 80),
                AutoSize = true
            };

            chkDesktop = new CheckBox
            {
                Text = "Create Desktop Shortcut (POSAI Pharmacy)",
                Checked = true,
                Location = new Point(5, 110),
                AutoSize = true
            };

            chkStartMenu = new CheckBox
            {
                Text = "Create Start Menu Shortcut",
                Checked = true,
                Location = new Point(5, 140),
                AutoSize = true
            };

            chkLaunch = new CheckBox
            {
                Text = "Launch POSAI automatically after installation",
                Checked = true,
                Location = new Point(5, 170),
                AutoSize = true
            };

            configPanel.Controls.Add(pathLabel);
            configPanel.Controls.Add(pathTextBox);
            configPanel.Controls.Add(browseButton);
            configPanel.Controls.Add(shortcutHeaderLabel);
            configPanel.Controls.Add(chkDesktop);
            configPanel.Controls.Add(chkStartMenu);
            configPanel.Controls.Add(chkLaunch);

            // --- Progress Panel ---
            progressPanel = new Panel
            {
                Location = new Point(24, 95),
                Size = new Size(592, 240),
                Visible = false
            };

            statusLabel = new Label
            {
                Text = "Preparing installation...",
                Font = new Font("Segoe UI", 12F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.White,
                Location = new Point(0, 50),
                Size = new Size(592, 30),
                TextAlign = ContentAlignment.MiddleCenter
            };

            progressBar = new ProgressBar
            {
                Location = new Point(46, 95),
                Size = new Size(500, 24),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };

            subStatusLabel = new Label
            {
                Text = "Please wait while files are extracted...",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(172, 172, 172),
                Location = new Point(0, 130),
                Size = new Size(592, 30),
                TextAlign = ContentAlignment.MiddleCenter
            };

            progressPanel.Controls.Add(statusLabel);
            progressPanel.Controls.Add(progressBar);
            progressPanel.Controls.Add(subStatusLabel);

            // --- Footer / Buttons ---
            footerPanel = new Panel
            {
                BackColor = Color.FromArgb(34, 37, 42),
                Location = new Point(0, 355),
                Size = new Size(640, 65)
            };

            btnCancel = new Button
            {
                Text = "Cancel",
                BackColor = Color.FromArgb(51, 54, 61),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(24, 15),
                Size = new Size(100, 35),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Click += (s, e) => this.Close();

            btnInstall = new Button
            {
                Text = "Install",
                BackColor = Color.FromArgb(77, 144, 254),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(516, 15),
                Size = new Size(100, 35),
                Cursor = Cursors.Hand
            };
            btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Click += BtnInstall_Click;

            footerPanel.Controls.Add(btnCancel);
            footerPanel.Controls.Add(btnInstall);

            this.Controls.Add(titleLabel);
            this.Controls.Add(subtitleLabel);
            this.Controls.Add(headerSeparator);
            this.Controls.Add(configPanel);
            this.Controls.Add(progressPanel);
            this.Controls.Add(footerPanel);
        }

        private void BrowseButton_Click(object? sender, EventArgs e)
        {
            using var dlg = new FolderBrowserDialog();
            dlg.Description = "Select Destination Folder for POSAI";
            dlg.SelectedPath = pathTextBox.Text;
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                pathTextBox.Text = dlg.SelectedPath;
            }
        }

        private async void BtnInstall_Click(object? sender, EventArgs e)
        {
            if (isCompleted)
            {
                if (chkLaunch.Checked)
                {
                    try
                    {
                        string exePath = Path.Combine(pathTextBox.Text.Trim(), "POSAI.exe");
                        if (File.Exists(exePath))
                        {
                            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Failed to launch POSAI: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                this.Close();
                return;
            }

            if (isInstalling) return;

            string targetDir = pathTextBox.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("Please specify a valid installation directory.", "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            isInstalling = true;
            configPanel.Visible = false;
            progressPanel.Visible = true;
            btnCancel.Enabled = false;
            btnInstall.Enabled = false;

            try
            {
                await Task.Run(() => PerformInstallation(targetDir));

                statusLabel.Text = "Installation Completed Successfully!";
                subStatusLabel.Text = "POSAI Pharmacy Point of Sale is ready to use.";
                progressBar.Value = 100;
                btnInstall.Text = "Finish";
                btnInstall.Enabled = true;
                isCompleted = true;

                if (_isSilent)
                {
                    await Task.Delay(500);
                    try
                    {
                        string exePath = Path.Combine(targetDir, "POSAI.exe");
                        if (File.Exists(exePath))
                        {
                            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                        }
                    }
                    catch { }
                    this.Close();
                }
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Installation Encountered an Error";
                subStatusLabel.Text = ex.Message;
                btnCancel.Enabled = true;
                btnInstall.Enabled = true;
                btnInstall.Text = "Retry";
                isInstalling = false;
            }
        }

        private void PerformInstallation(string targetDir)
        {
            UpdateStatus("Stopping running POSAI processes...", 5);
            try
            {
                foreach (var proc in Process.GetProcessesByName("POSAI"))
                {
                    try { proc.Kill(); proc.WaitForExit(3000); } catch { }
                }
            }
            catch { }

            UpdateStatus("Creating installation directory...", 10);
            Directory.CreateDirectory(targetDir);

            UpdateStatus("Extracting application package...", 20);
            var assembly = Assembly.GetExecutingAssembly();
            
            using (Stream? stream = assembly.GetManifestResourceStream("POSAI.Setup.payload.zip"))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded installation payload not found.");

                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    int total = zip.Entries.Count;
                    int current = 0;

                    foreach (var entry in zip.Entries)
                    {
                        current++;
                        int percent = 20 + (int)((current / (double)total) * 60);

                        string destinationPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                        if (!destinationPath.StartsWith(Path.GetFullPath(targetDir), StringComparison.OrdinalIgnoreCase))
                        {
                            continue; // Zip slip protection
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destinationPath);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                            entry.ExtractToFile(destinationPath, overwrite: true);
                        }

                        UpdateStatus($"Extracting: {entry.Name}", percent);
                    }
                }
            }

            string targetExe = Path.Combine(targetDir, "POSAI.exe");

            if (chkDesktop.Checked)
            {
                try
                {
                    UpdateStatus("Creating Desktop shortcut...", 85);
                    string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    CreateShortcut(Path.Combine(desktopPath, "POSAI Pharmacy.lnk"), targetExe, targetDir);
                }
                catch { /* Ignore shortcut errors */ }
            }

            if (chkStartMenu.Checked)
            {
                try
                {
                    UpdateStatus("Creating Start Menu shortcut...", 90);
                    string startMenuPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "POSAI");
                    Directory.CreateDirectory(startMenuPath);
                    CreateShortcut(Path.Combine(startMenuPath, "POSAI Pharmacy.lnk"), targetExe, targetDir);
                }
                catch { /* Ignore shortcut errors */ }
            }

            UpdateStatus("Configuring uninstall script...", 95);
            CreateUninstallScript(targetDir);

            UpdateStatus("Finalizing setup...", 100);
        }

        private void UpdateStatus(string text, int percent)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => UpdateStatus(text, percent)));
                return;
            }
            subStatusLabel.Text = text;
            progressBar.Value = Math.Min(100, Math.Max(0, percent));
        }

        private void CreateShortcut(string shortcutPath, string targetExePath, string workingDir)
        {
            try
            {
                try { if (File.Exists(shortcutPath)) File.Delete(shortcutPath); } catch { }

                var escShortcutPath = shortcutPath.Replace("'", "''");
                var escTargetExePath = targetExePath.Replace("'", "''");
                var escWorkingDir = workingDir.Replace("'", "''");

                var script = $"$WshShell = New-Object -ComObject WScript.Shell; " +
                             $"$Shortcut = $WshShell.CreateShortcut('{escShortcutPath}'); " +
                             $"$Shortcut.TargetPath = '{escTargetExePath}'; " +
                             $"$Shortcut.WorkingDirectory = '{escWorkingDir}'; " +
                             $"$Shortcut.IconLocation = '{escTargetExePath},0'; " +
                             $"$Shortcut.Save();";

                var startInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                using (var process = Process.Start(startInfo))
                {
                    process?.WaitForExit();
                }
            }
            catch { }
        }

        private void CreateUninstallScript(string targetDir)
        {
            try
            {
                string uninstallScriptPath = Path.Combine(targetDir, "uninstall.bat");
                string content =
                    "@echo off\r\n" +
                    "echo Stopping POSAI processes...\r\n" +
                    "taskkill /F /IM POSAI.exe 2>nul\r\n" +
                    "timeout /t 1 /nobreak >nul\r\n" +
                    "echo Removing Desktop Shortcuts...\r\n" +
                    "del /f /q \"%userprofile%\\Desktop\\POSAI Pharmacy.lnk\" 2>nul\r\n" +
                    "del /f /q \"%public%\\Desktop\\POSAI Pharmacy.lnk\" 2>nul\r\n" +
                    "echo Removing Start Menu Shortcuts...\r\n" +
                    "rmdir /s /q \"%appdata%\\Microsoft\\Windows\\Start Menu\\Programs\\POSAI\" 2>nul\r\n" +
                    "rmdir /s /q \"%programdata%\\Microsoft\\Windows\\Start Menu\\Programs\\POSAI\" 2>nul\r\n" +
                    "echo Deleting POSAI Installation Directory...\r\n" +
                    "set \"INSTALL_DIR=%~dp0\"\r\n" +
                    "cd \\\r\n" +
                    "rmdir /s /q \"%INSTALL_DIR%\"\r\n";
                File.WriteAllText(uninstallScriptPath, content);
            }
            catch { }
        }
    }
}
