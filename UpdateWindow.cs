using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopProfiles
{
    internal sealed class UpdateWindow : Form
    {
        private readonly Func<Task<UpdateRelease>> check;
        private readonly Label latest;
        private readonly Label status;
        private readonly Label installNote;
        private readonly ProgressBar progress;
        private readonly Button action;
        private readonly Button dismiss;
        private UpdateRelease release;
        private CancellationTokenSource download;
        private bool closing;
        private bool closeAfterCancel;

        internal UpdateWindow(Version current, Func<Task<UpdateRelease>> check)
        {
            this.check = check;
            Text = "Claude Profile Launcher updates";
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(249, 248, 245);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var layout = new TableLayoutPanel {
                ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(20)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));
            Controls.Add(layout);
            var currentLabel = Message("Current version: " + current.ToString(3));
            layout.Controls.Add(currentLabel);
            latest = Message("Latest release: checking…");
            layout.Controls.Add(latest);
            status = Message("Checking for updates…");
            status.Margin = new Padding(0, 12, 0, 8);
            layout.Controls.Add(status);

            progress = new ProgressBar {
                Dock = DockStyle.Fill, Height = 14, Margin = new Padding(0, 0, 0, 8),
                AccessibleName = "Download progress", Visible = false
            };
            layout.Controls.Add(progress);
            string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "DesktopProfiles", "DesktopProfiles.exe");
            bool portable = !string.Equals(Application.ExecutablePath, installed, StringComparison.OrdinalIgnoreCase);
            installNote = Message(portable
                ? "This installs Claude Profile Launcher for this Windows user and opens the installed copy. To update the portable folder itself, use the portable ZIP."
                : "This installs the update for this Windows user and restarts Claude Profile Launcher.");
            installNote.Visible = false;
            layout.Controls.Add(installNote);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 12, 0, 0) };
            dismiss = AccountsWindow.ActionButton("Close", false);
            action = AccountsWindow.ActionButton("Check again", true);
            dismiss.Margin = Padding.Empty;
            action.Margin = new Padding(0, 0, 7, 0);
            action.Visible = false;
            dismiss.Click += delegate {
                if (download != null) CancelDownload();
                else Close();
            };
            action.Click += async delegate {
                if (release == null) await CheckAsync();
                else await InstallAsync();
            };
            buttons.Controls.Add(dismiss);
            buttons.Controls.Add(action);
            layout.Controls.Add(buttons);
            CancelButton = dismiss;
            dismiss.DialogResult = DialogResult.None;
            Shown += async delegate { await CheckAsync(); };
        }

        private static Label Message(string text)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(420, 0),
                UseMnemonic = false, Margin = new Padding(0, 0, 0, 4) };
        }

        private async Task CheckAsync()
        {
            action.Visible = false;
            installNote.Visible = false;
            latest.Text = "Latest release: checking…";
            status.Text = "Checking GitHub Releases…";
            try
            {
                var found = await check();
                if (closing || IsDisposed) return;
                release = found;
                latest.Text = "Latest release: " + (found == null ? "no newer version" : found.Version.ToString(3));
                if (found == null)
                {
                    status.Text = "Claude Profile Launcher is up to date.";
                    action.Text = "Check again";
                }
                else
                {
                    status.Text = string.Format("An update is available ({0:0.#} MB).", found.Size / 1048576.0);
                    installNote.Visible = true;
                    action.Text = "Install update";
                }
            }
            catch (Exception ex)
            {
                if (closing || IsDisposed) return;
                release = null;
                latest.Text = "Latest release: unavailable";
                status.Text = "Could not check for updates. " + ex.Message;
                action.Text = "Retry";
            }
            if (!closing && !IsDisposed) action.Visible = true;
        }

        private async Task InstallAsync()
        {
            if (download != null) return;
            var cancellation = new CancellationTokenSource();
            download = cancellation;
            string setup = null;
            action.Visible = false;
            dismiss.Text = "Cancel download";
            status.Text = "Downloading and verifying the installer…";
            progress.Value = 0;
            progress.Visible = true;
            try
            {
                var reporter = new Progress<int>(delegate(int percent) {
                    if (!closing && !IsDisposed && download == cancellation && !cancellation.IsCancellationRequested)
                        progress.Value = Math.Max(0, Math.Min(100, percent));
                });
                setup = await UpdateService.DownloadAsync(release, reporter, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (closing || IsDisposed) return;
                UpdateInstaller.Start(setup, release.Version, release.Sha256);
                setup = null; // The helper now owns the verified installer.
                download = null;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                if (!closing && !IsDisposed) status.Text = cancellation.IsCancellationRequested
                    ? "Download canceled." : "Could not install this update. " + ex.Message;
            }
            finally
            {
                if (setup != null)
                {
                    try
                    {
                        File.Delete(setup);
                        Directory.Delete(Path.GetDirectoryName(setup), false);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                download = null;
                cancellation.Dispose();
                if (!closing && !IsDisposed && DialogResult != DialogResult.OK)
                {
                    progress.Visible = false;
                    action.Text = "Retry installation";
                    action.Visible = true;
                    dismiss.Text = "Close";
                    dismiss.Enabled = true;
                    if (closeAfterCancel) Close();
                }
            }
        }

        private void CancelDownload()
        {
            dismiss.Enabled = false;
            status.Text = "Canceling download…";
            download.Cancel();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (download != null && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                closeAfterCancel = true;
                CancelDownload();
                return;
            }
            closing = !e.Cancel;
            if (closing && download != null) download.Cancel();
        }
    }
}
