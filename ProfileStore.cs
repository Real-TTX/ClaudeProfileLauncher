using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DesktopProfiles
{
    internal sealed class AccountProfile
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly string DataDirectory;

        internal AccountProfile(string id, string name, string dataDirectory)
        {
            Id = id;
            Name = name;
            DataDirectory = dataDirectory;
        }

        internal bool IsDefault { get { return DataDirectory == null; } }
    }

    internal sealed class ProfileStore
    {
        private readonly string root;
        private const string DefaultId = "standard";

        internal ProfileStore(string root)
        {
            this.root = root;
        }

        internal static ProfileStore ForApp(string localAppData, string appId)
        {
            if (String.IsNullOrEmpty(appId) || !Regex.IsMatch(appId, @"\A[a-z0-9][a-z0-9-]{0,80}\z"))
                throw new ArgumentException("The app ID is invalid.");
            // Both launchers use the same path and write lock for Claude, including new installations.
            if (appId == "claude") return new ProfileStore(Path.Combine(localAppData, "ClaudeKonten"));
            return new ProfileStore(Path.Combine(localAppData, "DesktopProfiles", "Daten", appId));
        }

        private string LabelFile(string id)
        {
            return Path.Combine(root, "Konten", id + ".txt");
        }

        internal List<AccountProfile> Load()
        {
            string defaultLabel = LabelFile(DefaultId);
            string labels = Path.GetDirectoryName(defaultLabel);
            var profiles = new List<AccountProfile>();
            if (Directory.Exists(labels))
            {
                foreach (string file in Directory.EnumerateFiles(labels, "*.txt"))
                {
                    string id = Path.GetFileNameWithoutExtension(file);
                    Guid guid;
                    if (!Guid.TryParseExact(id, "N", out guid)) continue;
                    profiles.Add(new AccountProfile(id, File.ReadAllText(file), Path.Combine(root, "Profile", id)));
                }
            }
            string defaultName = "Default account";
            if (File.Exists(defaultLabel)) defaultName = File.ReadAllText(defaultLabel);
            else
            {
                // Earlier releases allowed the new English default label as a custom account name.
                var existing = new HashSet<string>(profiles.Select(p => p.Name), StringComparer.CurrentCultureIgnoreCase);
                for (int suffix = 2; existing.Contains(defaultName); suffix++)
                    defaultName = "Default account (" + suffix + ")";
            }
            var result = new List<AccountProfile> { new AccountProfile(DefaultId, defaultName, null) };
            result.AddRange(profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
            return result;
        }

        // Labels can change. A login's data directory is derived only from its permanent ID.
        internal string SaveName(AccountProfile existing, string input)
        {
            string name = (input ?? "").Trim();
            if (name.Length == 0 || name.Length > 60 || name.Any(char.IsControl))
                throw new ArgumentException("Enter an account name with 1 to 60 visible characters.");

            using (var gate = new Mutex(false, @"Local\ClaudeKonten.ProfileStore"))
            {
                try
                {
                    if (!gate.WaitOne(TimeSpan.FromSeconds(4)))
                        throw new IOException("The account list is busy. Please try again.");
                }
                catch (AbandonedMutexException) { /* The previous writer exited. */ }
                try
                {
                    string id = existing == null ? Guid.NewGuid().ToString("N") : existing.Id;
                    if (Load().Any(p => p.Id != id && string.Equals(p.Name, name,
                            StringComparison.CurrentCultureIgnoreCase)))
                        throw new ArgumentException("This app already has an account with that name.");
                    string file = LabelFile(id);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(staging, name, new UTF8Encoding(false));
                        if (File.Exists(file)) File.Replace(staging, file, null);
                        else File.Move(staging, file);
                    }
                    finally
                    {
                        if (File.Exists(staging)) File.Delete(staging);
                    }
                    return id;
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }
}
