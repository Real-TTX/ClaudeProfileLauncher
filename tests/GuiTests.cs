using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopProfiles
{
    // The test executable links the real picker, catalog and stores, and records launch requests.
    internal static class AppLauncher
    {
        internal static readonly ConcurrentQueue<Tuple<string, string, string>> Requests =
            new ConcurrentQueue<Tuple<string, string, string>>();

        internal static void Open(DesktopApp target, string profile, string workingDirectory)
        {
            Requests.Enqueue(Tuple.Create(target.Id, profile, workingDirectory));
        }
    }

    internal sealed class UpdateRelease { }

    internal static class UpdateService
    {
        internal static Task<UpdateRelease> CheckAsync(Version current, CancellationToken token)
        {
            return Task.FromResult<UpdateRelease>(null);
        }
    }

    internal sealed class UpdateWindow : Form
    {
        internal UpdateWindow(Version version, Func<Task<UpdateRelease>> check) { }
    }

    internal static class GuiTests
    {
        private static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (Control nested in Descendants(child)) yield return nested;
            }
        }

        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        private static void ClickAndCheck(Button button, string target, string expectedPath, string expectedWorkingDirectory)
        {
            Check(button.Visible && button.Enabled, "The selected account action is unavailable: " + button.Text);
            button.PerformClick();
            var elapsed = Stopwatch.StartNew();
            while ((!button.Enabled || AppLauncher.Requests.IsEmpty) && elapsed.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Tuple<string, string, string> call;
            Check(AppLauncher.Requests.TryDequeue(out call) && AppLauncher.Requests.IsEmpty,
                "The button must issue one launch request: " + button.Text);
            Check(call.Item1 == target && call.Item2 == expectedPath && call.Item3 == expectedWorkingDirectory,
                "The picker routed the selected profile to the wrong application or directory: " + button.Text);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            string local = Path.Combine(args[0], "GUI profiles");
            string desktopRoot = Path.Combine(local, "ClaudeKonten");
            string cliRoot = Path.Combine(local, "DesktopProfiles", "Daten", "claude-code");
            string desktopId = Guid.NewGuid().ToString("N"), cliId = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(desktopRoot, "Konten"));
            Directory.CreateDirectory(Path.Combine(cliRoot, "Konten"));
            File.WriteAllText(Path.Combine(desktopRoot, "Konten", desktopId + ".txt"), "Company");
            File.WriteAllText(Path.Combine(cliRoot, "Konten", cliId + ".txt"), "Company");

            Application.EnableVisualStyles();
            using (var form = new AccountsWindow(local))
            {
                form.Show();
                Application.DoEvents();
                var controls = Descendants(form).ToArray();
                var picker = controls.OfType<ComboBox>().Single();
                var labels = picker.Items.Cast<string>().ToArray();
                Check(labels.Count(x => x == "Claude") == 1 && !labels.Contains("Claude Desktop")
                    && !labels.Contains("Claude Code"), "The app picker must have one built-in Claude entry.");
                picker.SelectedItem = "Claude";
                var list = controls.OfType<ListView>().Single();
                var row = list.Items.Cast<ListViewItem>().Single(item => item.Text == "Company");
                row.Selected = true;
                row.Focused = true;
                var working = controls.OfType<TextBox>().Single(box => box.AccessibleName == "CLI working folder");
                Check(working.Visible, "Claude is missing its CLI working folder.");
                working.Text = local;
                var desktop = controls.OfType<Button>().Single(button => button.Text == "Open desktop app");
                var terminal = controls.OfType<Button>().Single(button => button.Text == "Open CLI");
                ClickAndCheck(desktop, "claude", Path.Combine(desktopRoot, "Profile", desktopId), null);
                ClickAndCheck(terminal, "claude-code", Path.Combine(cliRoot, "Profile", cliId), local);
                picker.SelectedItem = "Microsoft Edge";
                Check(!terminal.Visible && !working.Visible, "Desktop-only apps must only show desktop actions.");
                form.Close();
            }
            Console.WriteLine("Passed: single Claude picker entry, selected row routes both launch buttons to the original directories.");
            return 0;
        }
    }
}
