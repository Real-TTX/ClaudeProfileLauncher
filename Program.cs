using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Claude Profile Launcher")]
[assembly: AssemblyProduct("Claude Profile Launcher")]
[assembly: AssemblyDescription("Windows launcher for Claude Desktop, Claude Code and other apps with multiple accounts")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace DesktopProfiles
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "--apply-update") return UpdateInstaller.Apply(args);
            if (args.Length == 1 && (args[0] == "--install" || args[0] == "--install-quiet"))
            {
                bool interactive = args[0] == "--install";
                try
                {
                    Installer.Install();
                    if (interactive) MessageBox.Show("You can now open Claude Profile Launcher from the Windows Start menu.",
                        "Claude Profile Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                catch (Exception ex)
                {
                    if (interactive) MessageBox.Show(ex.Message, "Claude Profile Launcher",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }
            Task.Run(delegate { UpdateInstaller.CleanStaleHelpers(); });
            Application.Run(new AccountsWindow(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
            return 0;
        }
    }

    internal sealed class AccountsWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(39, 38, 35);
        private static readonly Color Muted = Color.FromArgb(83, 80, 74);
        private static readonly Color Accent = Color.FromArgb(41, 79, 108);
        private ProfileStore store;
        private readonly string localAppData;
        private List<DesktopApp> catalog;
        private DesktopApp claudeCode;
        private readonly ComboBox apps;
        private readonly Button addApp;
        private readonly ListView accounts;
        private readonly TableLayoutPanel workspace;
        private readonly TextBox workingFolder;
        private readonly Button add;
        private readonly Button rename;
        private readonly Button open;
        private readonly Button openCli;
        private readonly Label hint;
        private readonly LinkLabel updates;
        private readonly CancellationTokenSource updateLifetime = new CancellationTokenSource();
        private Task<UpdateRelease> activeCheck;
        private static readonly Version CurrentVersion = new Version(typeof(Program).Assembly.GetName().Version.ToString(3));
        private bool opening;

        internal AccountsWindow(string localAppData)
        {
            this.localAppData = localAppData;
            Text = "Claude Profile Launcher";
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            BackColor = Color.FromArgb(249, 248, 245);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(680, 490);
            MinimumSize = new Size(630, 460);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(24, 21, 24, 20),
                ColumnCount = 1, RowCount = 6
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2,
                RowCount = 1, Margin = new Padding(0, 0, 0, 15) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var heading = new Label {
                Text = "Choose an app and account", AutoSize = true, Font = new Font(Font.FontFamily, 19),
                Margin = Padding.Empty
            };
            updates = new LinkLabel { Text = "Updates", AutoSize = true, Anchor = AnchorStyles.Right,
                AccessibleDescription = "Check for and install Claude Profile Launcher updates.", LinkColor = Accent };
            updates.LinkClicked += delegate {
                using (var dialog = new UpdateWindow(CurrentVersion, CheckForUpdates))
                    if (dialog.ShowDialog(this) == DialogResult.OK) Close();
            };
            header.Controls.Add(heading, 0, 0);
            header.Controls.Add(updates, 1, 0);
            layout.Controls.Add(header, 0, 0);

            var chooser = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 15) };
            chooser.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            chooser.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            chooser.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            chooser.Controls.Add(new Label { Text = "&App", AutoSize = true, Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 10, 0) }, 0, 0);
            apps = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "App",
                Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 8, 0) };
            apps.SelectedIndexChanged += delegate { SelectApp(); };
            chooser.Controls.Add(apps, 1, 0);
            addApp = ActionButton("Add app…", false);
            addApp.Margin = Padding.Empty;
            addApp.Click += delegate { AddApplication(); };
            chooser.Controls.Add(addApp, 2, 0);
            layout.Controls.Add(chooser, 0, 1);

            accounts = new ListView {
                AccessibleName = "Accounts for the selected app", Dock = DockStyle.Fill, View = View.Details,
                FullRowSelect = true, MultiSelect = false, HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = Padding.Empty
            };
            accounts.Columns.Add("Account", 290);
            accounts.Columns.Add("Profile", 230);
            accounts.Resize += delegate {
                int width = Math.Max(240, accounts.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
                accounts.Columns[0].Width = width * 54 / 100;
                accounts.Columns[1].Width = width - accounts.Columns[0].Width;
            };
            accounts.SelectedIndexChanged += delegate { SetState(); };
            accounts.ItemActivate += async delegate { await OpenSelected(); };
            layout.Controls.Add(accounts, 0, 2);

            workspace = new TableLayoutPanel {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1,
                Visible = false, Margin = new Padding(0, 10, 0, 0)
            };
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            workspace.Controls.Add(new Label {
                Text = "CLI working folder", AutoSize = true, Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 10, 0)
            }, 0, 0);
            workingFolder = new TextBox {
                ReadOnly = true, AccessibleName = "CLI working folder",
                Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 8, 0)
            };
            workspace.Controls.Add(workingFolder, 1, 0);
            var browse = ActionButton("&Browse…", false);
            browse.Margin = Padding.Empty;
            browse.Click += delegate {
                using (var dialog = new FolderBrowserDialog {
                    Description = "Choose the working folder for this terminal session.",
                    SelectedPath = workingFolder.Text
                }) {
                    if (dialog.ShowDialog(this) == DialogResult.OK) workingFolder.Text = dialog.SelectedPath;
                }
            };
            workspace.Controls.Add(browse, 2, 0);
            layout.Controls.Add(workspace, 0, 3);

            hint = new Label {
                AutoSize = true, Dock = DockStyle.Fill, ForeColor = Muted,
                Margin = new Padding(0, 12, 0, 16), MinimumSize = new Size(0, 43)
            };
            layout.Controls.Add(hint, 0, 4);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            add = ActionButton("Add a&ccount…", false);
            rename = ActionButton("&Rename…", false);
            open = ActionButton("&Launch desktop app", true);
            openCli = ActionButton("Open CLI", true);
            openCli.Margin = new Padding(8, 0, 0, 0);
            add.Click += delegate { EditName(true); };
            rename.Click += delegate { EditName(false); };
            open.Click += async delegate { await OpenSelected(); };
            openCli.Click += async delegate { await OpenSelected(true); };
            actions.Controls.Add(add, 0, 0);
            actions.Controls.Add(rename, 1, 0);
            actions.Controls.Add(open, 3, 0);
            actions.Controls.Add(openCli, 4, 0);
            layout.Controls.Add(actions, 0, 5);
            Shown += async delegate {
                LoadApps(null);
                apps.Focus();
                try { await CheckForUpdates(); }
                catch (Exception) { /* A manual check displays network or release errors. */ }
            };
            FormClosed += delegate { updateLifetime.Cancel(); updateLifetime.Dispose(); };
        }

        private Task<UpdateRelease> CheckForUpdates()
        {
            if (activeCheck == null || activeCheck.IsCompleted) activeCheck = FetchRelease();
            return activeCheck;
        }

        private async Task<UpdateRelease> FetchRelease()
        {
            var token = updateLifetime.Token;
            var release = await UpdateService.CheckAsync(CurrentVersion, token);
            if (!token.IsCancellationRequested && !IsDisposed)
                updates.Text = release == null ? "Updates" : "Update available";
            return release;
        }

        private DesktopApp SelectedApp
        {
            get { return catalog != null && apps.SelectedIndex >= 0 ? catalog[apps.SelectedIndex] : null; }
        }

        private void LoadApps(string selectedId)
        {
            try
            {
                var available = AppCatalog.List();
                apps.Items.Clear();
                claudeCode = available.Find(app => app.Id == "claude-code");
                catalog = available.FindAll(app => app.Id != "claude-code");
                foreach (var app in catalog)
                {
                    string label = app.Id == "claude" ? "Claude" : app.Name;
                    if (app.CustomExecutable != null) label += " (custom app)";
                    apps.Items.Add(label);
                }
                if (catalog.Count > 0) apps.SelectedIndex = Math.Max(0, catalog.FindIndex(app => app.Id == selectedId));
            }
            catch (Exception ex) { ShowError(ex); }
            SetState();
        }

        private void SelectApp()
        {
            accounts.Items.Clear();
            store = null;
            if (SelectedApp != null)
            {
                try { store = ProfileStore.ForApp(localAppData, SelectedApp.Id); }
                catch (Exception ex) { ShowError(ex); }
            }
            if (store != null) Reload(null);
            else SetState();
        }

        private void AddApplication()
        {
            using (var file = new OpenFileDialog {
                Title = "Choose a Chromium or Electron app",
                Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                using (var name = new NameWindow("Add app", "&App name",
                    Path.GetFileNameWithoutExtension(file.FileName),
                    "The app must support --user-data-dir to open a separate profile.", "Add app"))
                {
                    while (name.ShowDialog(this) == DialogResult.OK)
                    {
                        try { LoadApps(AppCatalog.AddCustom(file.FileName, name.AccountName).Id); return; }
                        catch (ArgumentException ex) { ShowError(ex); }
                        catch (Exception ex) { ShowError(ex); return; }
                    }
                }
            }
        }

        internal static Button ActionButton(string caption, bool primary)
        {
            var button = new Button {
                Text = caption, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(9, 4, 9, 4), FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, primary ? 0 : 7, 0),
                BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(197, 194, 187);
            return button;
        }

        private AccountProfile Selected
        {
            get { return accounts.SelectedItems.Count == 1 ? accounts.SelectedItems[0].Tag as AccountProfile : null; }
        }

        private void SetState()
        {
            var profile = Selected;
            if (open == null) return;
            var app = SelectedApp;
            bool terminal = app != null && app.IsTerminal;
            bool claude = app != null && app.Id == "claude";
            workspace.Visible = terminal || claude;
            workspace.Enabled = !opening;
            open.Text = claude ? "Open desktop app" : terminal ? "Open &terminal" : "&Launch desktop app";
            open.Enabled = !opening && profile != null;
            openCli.Visible = claude;
            openCli.Enabled = open.Enabled && claudeCode != null;
            rename.Enabled = open.Enabled;
            add.Enabled = !opening && store != null;
            accounts.Enabled = !opening;
            apps.Enabled = addApp.Enabled = !opening;
            updates.Enabled = !opening;
            if (opening) return;
            if (profile == null || app == null) hint.Text = "Select an account.";
            else if (claude) hint.Text = "Open CLI starts Claude Code in the folder above. Sign in separately in Claude Desktop and Claude Code on first use.";
            else if (terminal && profile.IsDefault) hint.Text = "Opens " + app.Name + " with your usual CLI settings and sign-in.";
            else if (terminal) hint.Text = "Opens " + app.Name + " in a terminal with separate settings for “" +
                profile.Name + "”. Sign in from the terminal.";
            else if (profile.IsDefault) hint.Text = "Opens " + app.Name + " with its existing default profile.";
            else hint.Text = "Opens " + app.Name + " with a separate data folder for “" + profile.Name + "”.";
        }

        private void ShowError(Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Reload(string selectedId)
        {
            try
            {
                var profiles = store.Load();
                accounts.BeginUpdate();
                try
                {
                    accounts.Items.Clear();
                    foreach (var profile in profiles)
                    {
                        var row = new ListViewItem(profile.Name);
                        row.SubItems.Add(profile.IsDefault ? "App default" : "Separate profile");
                        row.Tag = profile;
                        accounts.Items.Add(row);
                        if (profile.Id == selectedId || (selectedId == null && profile.IsDefault))
                        {
                            row.Selected = true;
                            row.Focused = true;
                            row.EnsureVisible();
                        }
                    }
                }
                finally { accounts.EndUpdate(); }
            }
            catch (Exception ex) { ShowError(ex); }
            SetState();
        }

        private void EditName(bool create)
        {
            var profile = create ? null : Selected;
            if (opening || (!create && profile == null)) return;
            string help = SelectedApp.Id == "claude" ? "Use this account in Claude Desktop and Claude Code. Sign in separately the first time you open each."
                : SelectedApp.IsTerminal ? "Sign in from this account’s terminal on first launch."
                : "Sign in from this account’s app window on first launch.";
            using (var dialog = new NameWindow(create ? "Add account" : "Rename account", "&Account name",
                create ? "" : profile.Name, create ? help : null, create ? "Create account" : "Save"))
            {
                while (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    string id;
                    try { id = store.SaveName(profile, dialog.AccountName); }
                    catch (ArgumentException ex) { ShowError(ex); continue; }
                    catch (Exception ex) { ShowError(ex); return; }
                    Reload(id);
                    return;
                }
            }
        }

        private async Task OpenSelected(bool useClaudeCode = false)
        {
            var profile = Selected;
            var app = useClaudeCode ? claudeCode : SelectedApp;
            if (opening || profile == null || app == null) return;
            if (useClaudeCode && (SelectedApp == null || SelectedApp.Id != "claude")) return;
            if (app.CustomExecutable != null && !File.Exists(app.CustomExecutable))
            {
                using (var file = new OpenFileDialog {
                    Title = "Locate the executable for " + app.Name,
                    Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true })
                {
                    if (file.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        app = AppCatalog.RelinkCustom(app, file.FileName);
                        catalog[apps.SelectedIndex] = app;
                    }
                    catch (Exception ex) { ShowError(ex); return; }
                }
            }
            opening = true;
            SetState();
            string directory = app.IsTerminal ? workingFolder.Text : null;
            string dataDirectory = useClaudeCode ? profile.CliDataDirectory : profile.DataDirectory;
            if (app.IsTerminal) hint.Text = "Opening " + app.Name + " in a terminal…";
            else if (profile.IsDefault) hint.Text = "Opening " + app.Name + "…";
            else hint.Text = "Checking the profile for “" + profile.Name + "”. Wait for confirmation before signing in.";
            bool opened = false;
            try
            {
                await Task.Run(delegate { AppLauncher.Open(app, dataDirectory, directory); });
                opened = true;
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            finally
            {
                opening = false;
                if (!IsDisposed)
                {
                    SetState();
                    if (opened && app.IsTerminal)
                        hint.Text = "Started a terminal for " + app.Name + " using “" + profile.Name + "”.";
                    else if (opened && !profile.IsDefault)
                        hint.Text = app.Name + " opened with the profile “" + profile.Name + "”." +
                            (app.Id == "claude" ? " If the browser offers “Log in with code”, enter that code in this profile’s Claude window." : "");
                }
            }
        }
    }

    internal sealed class NameWindow : Form
    {
        private readonly TextBox nameBox;
        internal string AccountName { get { return nameBox.Text; } }

        internal NameWindow(string title, string field, string initial, string description, string submit)
        {
            Text = title;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1,
                Padding = new Padding(20), Dock = DockStyle.Fill };
            Controls.Add(layout);
            layout.Controls.Add(new Label {
                Text = field, AutoSize = true, Margin = new Padding(0, 0, 0, 6)
            });
            nameBox = new TextBox { Width = 370, MaxLength = 60, AccessibleName = field.Replace("&", ""),
                Text = initial, Margin = Padding.Empty };
            layout.Controls.Add(nameBox);
            if (description != null)
                layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(370, 0),
                    Text = description,
                    Margin = new Padding(0, 8, 0, 0) });
            var actions = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 18, 0, 0) };
            var ok = AccountsWindow.ActionButton(submit, true);
            var cancel = AccountsWindow.ActionButton("Cancel", false);
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(ok);
            actions.Controls.Add(cancel);
            layout.Controls.Add(actions);
            nameBox.TextChanged += delegate { ok.Enabled = nameBox.Text.Trim().Length > 0; };
            ok.Enabled = nameBox.Text.Trim().Length > 0;
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += delegate { nameBox.SelectAll(); nameBox.Focus(); };
        }
    }
}
