using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Desktop Profiles")]
[assembly: AssemblyProduct("Desktop Profiles")]
[assembly: AssemblyDescription("Windows-Launcher für Apps mit mehreren Konten")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace DesktopProfiles
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && (args[0] == "--install" || args[0] == "--install-quiet"))
            {
                bool interactive = args[0] == "--install";
                try
                {
                    Installer.Install();
                    if (interactive) MessageBox.Show("Desktop Profiles ist im Windows-Startmenü verfügbar.",
                        "Desktop Profiles", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                catch (Exception ex)
                {
                    if (interactive) MessageBox.Show(ex.Message, "Desktop Profiles",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }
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
        private readonly ComboBox apps;
        private readonly Button addApp;
        private readonly ListView accounts;
        private readonly Button add;
        private readonly Button rename;
        private readonly Button open;
        private readonly Label hint;
        private bool opening;

        internal AccountsWindow(string localAppData)
        {
            this.localAppData = localAppData;
            Text = "Desktop Profiles";
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            BackColor = Color.FromArgb(249, 248, 245);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(640, 465);
            MinimumSize = new Size(580, 450);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(24, 21, 24, 20),
                ColumnCount = 1, RowCount = 5
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2,
                RowCount = 1, Margin = new Padding(0, 0, 0, 15) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var heading = new Label {
                Text = "App und Konto auswählen", AutoSize = true, Font = new Font(Font.FontFamily, 19),
                Margin = Padding.Empty
            };
            var updates = new LinkLabel { Text = "Updates", AutoSize = true, Anchor = AnchorStyles.Right,
                AccessibleDescription = "Öffnet die aktuelle Version auf GitHub.", LinkColor = Accent };
            updates.LinkClicked += delegate {
                try { Process.Start(new ProcessStartInfo("https://github.com/Real-TTX/DesktopProfiles/releases/latest") {
                    UseShellExecute = true }); }
                catch (Exception ex) { ShowError(ex); }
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
            addApp = ActionButton("App hinzufügen…", false);
            addApp.Margin = Padding.Empty;
            addApp.Click += delegate { AddApplication(); };
            chooser.Controls.Add(addApp, 2, 0);
            layout.Controls.Add(chooser, 0, 1);

            accounts = new ListView {
                AccessibleName = "Konten der ausgewählten App", Dock = DockStyle.Fill, View = View.Details,
                FullRowSelect = true, MultiSelect = false, HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = Padding.Empty
            };
            accounts.Columns.Add("Kontoname", 290);
            accounts.Columns.Add("Profil", 230);
            accounts.Resize += delegate {
                int width = Math.Max(240, accounts.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
                accounts.Columns[0].Width = width * 54 / 100;
                accounts.Columns[1].Width = width - accounts.Columns[0].Width;
            };
            accounts.SelectedIndexChanged += delegate { SetState(); };
            accounts.ItemActivate += async delegate { await OpenSelected(); };
            layout.Controls.Add(accounts, 0, 2);

            hint = new Label {
                AutoSize = true, Dock = DockStyle.Fill, ForeColor = Muted,
                Margin = new Padding(0, 12, 0, 16), MinimumSize = new Size(0, 43)
            };
            layout.Controls.Add(hint, 0, 3);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            add = ActionButton("&Konto hinzufügen…", false);
            rename = ActionButton("&Umbenennen…", false);
            open = ActionButton("&Starten", true);
            add.Click += delegate { EditName(true); };
            rename.Click += delegate { EditName(false); };
            open.Click += async delegate { await OpenSelected(); };
            actions.Controls.Add(add, 0, 0);
            actions.Controls.Add(rename, 1, 0);
            actions.Controls.Add(open, 3, 0);
            layout.Controls.Add(actions, 0, 4);
            Shown += delegate { LoadApps(null); apps.Focus(); };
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
                catalog = available;
                foreach (var app in catalog) apps.Items.Add(app.Name);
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
                store = ProfileStore.ForApp(localAppData, SelectedApp.Id);
            if (store != null) Reload(null);
            else SetState();
        }

        private void AddApplication()
        {
            using (var file = new OpenFileDialog {
                Title = "Programm für separate Chromium- oder Electron-Profile auswählen",
                Filter = "Windows-Programme (*.exe)|*.exe", CheckFileExists = true })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                using (var name = new NameWindow("App hinzufügen", "&App-Name",
                    Path.GetFileNameWithoutExtension(file.FileName),
                    "Die App muss den Startparameter --user-data-dir für getrennte Profile unterstützen.", "Hinzufügen"))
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
            open.Enabled = !opening && profile != null;
            rename.Enabled = open.Enabled;
            add.Enabled = !opening && store != null;
            accounts.Enabled = !opening;
            apps.Enabled = addApp.Enabled = !opening;
            if (opening) return;
            if (profile == null) hint.Text = "Wähle ein Konto aus.";
            else if (profile.IsDefault) hint.Text = "Öffnet das vorhandene Standardprofil von " + SelectedApp.Name + ".";
            else hint.Text = "Öffnet " + SelectedApp.Name + " mit einem eigenen Datenordner für „" + profile.Name + "“.";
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
                        row.SubItems.Add(profile.IsDefault ? "Standardprofil der App" : "Eigenes Profil");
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
            using (var dialog = new NameWindow(create ? "Konto hinzufügen" : "Konto umbenennen", "&Kontoname",
                create ? "" : profile.Name, create ? "Melde dich nach dem ersten Start im neuen App-Fenster an." : null,
                create ? "Konto anlegen" : "Speichern"))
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

        private async Task OpenSelected()
        {
            var profile = Selected;
            var app = SelectedApp;
            if (opening || profile == null || app == null) return;
            if (app.CustomExecutable != null && !File.Exists(app.CustomExecutable))
            {
                using (var file = new OpenFileDialog {
                    Title = app.Name + " wurde verschoben. Wähle die aktuelle Programmdatei.",
                    Filter = "Windows-Programme (*.exe)|*.exe", CheckFileExists = true })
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
            hint.Text = profile.IsDefault ? app.Name + " wird geöffnet …" :
                "Profil „" + profile.Name + "“ wird geprüft. Warte vor der Anmeldung auf die Bestätigung.";
            bool opened = false;
            try
            {
                await Task.Run(delegate { AppLauncher.Open(app, profile.DataDirectory); });
                opened = true;
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            finally
            {
                opening = false;
                if (!IsDisposed)
                {
                    SetState();
                    if (opened && !profile.IsDefault)
                        hint.Text = app.Name + " mit Profil „" + profile.Name + "“ geöffnet." +
                            (app.Id == "claude" ? " Wähle bei der ersten Anmeldung im Browser „Mit Code anmelden“, falls angeboten." : "");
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
            var cancel = AccountsWindow.ActionButton("Abbrechen", false);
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
