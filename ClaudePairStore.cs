using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DesktopProfiles
{
    // Called while holding the same writer mutex as the original ClaudeKonten launcher.
    // The index contains ID pairs only. All application data stays in its original directory.
    internal sealed class ClaudePairStore
    {
        private readonly string desktopRoot, cliRoot, index;
        private readonly bool cliView;
        private const string DefaultId = "standard";
        private const string Header = "DesktopProfiles Claude pairs v1";
        private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
        private static readonly StringComparer Names = StringComparer.CurrentCultureIgnoreCase;

        private sealed class Pair
        {
            internal readonly string Desktop, Cli;
            internal Pair(string desktop, string cli) { Desktop = desktop; Cli = cli; }
        }

        internal ClaudePairStore(string local, string appId)
        {
            desktopRoot = Path.Combine(local, "ClaudeKonten");
            cliRoot = Path.Combine(local, "DesktopProfiles", "Daten", "claude-code");
            index = Path.Combine(local, "DesktopProfiles", "Daten", "claude-pairs.tsv");
            cliView = appId == "claude-code";
        }

        internal List<AccountProfile> Load()
        {
            var desktop = Labels(desktopRoot);
            var cli = Labels(cliRoot);
            var pairs = ReadPairs();
            int previousCount = pairs.Count;
            var desktopsUsed = new HashSet<string>(pairs.Select(p => p.Desktop), Ids);
            var clisUsed = new HashSet<string>(pairs.Select(p => p.Cli), Ids);
            var newDesktops = desktop.Where(p => !desktopsUsed.Contains(p.Key)).ToList();
            var newClis = cli.Where(p => !clisUsed.Contains(p.Key)).ToList();

            // Only unbound legacy records participate in name matching. A later rename cannot
            // change an established pairing, even when the previous label is reused.
            foreach (var d in newDesktops)
            {
                var match = newClis.FindIndex(c => Names.Equals(c.Value, d.Value));
                if (match < 0) continue;
                string cliId = newClis[match].Key;
                pairs.Add(new Pair(d.Key, cliId));
                desktopsUsed.Add(d.Key);
                clisUsed.Add(cliId);
                newClis.RemoveAt(match);
            }
            foreach (var d in newDesktops.Where(d => !desktopsUsed.Contains(d.Key)))
            {
                string cliId = Counterpart(d.Key, cliRoot, cli, clisUsed);
                pairs.Add(new Pair(d.Key, cliId));
                desktopsUsed.Add(d.Key);
                clisUsed.Add(cliId);
            }
            foreach (var c in newClis)
            {
                string desktopId = Counterpart(c.Key, desktopRoot, desktop, desktopsUsed);
                pairs.Add(new Pair(desktopId, c.Key));
                desktopsUsed.Add(desktopId);
                clisUsed.Add(c.Key);
            }
            if (previousCount != pairs.Count)
            {
                string payload = String.Join("\n", new[] { Header }.Concat(pairs.Select(p => p.Desktop + "\t" + p.Cli)));
                ProfileStore.WriteAtomic(index, payload + "\n" + Checksum(payload));
            }

            var profiles = new List<AccountProfile>();
            var usedNames = new HashSet<string>(Names);
            var reserved = new HashSet<string>(desktop.Values.Concat(cli.Values), Names);
            foreach (var pair in pairs)
            {
                string name;
                if (!desktop.TryGetValue(pair.Desktop, out name) && !cli.TryGetValue(pair.Cli, out name)) continue;
                name = UniqueName(name, usedNames, reserved);
                string cliPath = Path.Combine(cliRoot, "Profile", pair.Cli);
                profiles.Add(new AccountProfile(cliView ? pair.Cli : pair.Desktop, name,
                    cliView ? cliPath : Path.Combine(desktopRoot, "Profile", pair.Desktop), cliPath, pair.Desktop));
            }
            string defaultName = DefaultLabel(desktopRoot) ?? DefaultLabel(cliRoot) ?? "Default account";
            var result = new List<AccountProfile> {
                new AccountProfile(DefaultId, UniqueName(defaultName, usedNames, reserved), null)
            };
            result.AddRange(profiles.OrderBy(p => p.Name, Names));
            return result;
        }

        private static SortedDictionary<string, string> Labels(string root)
        {
            var labels = new SortedDictionary<string, string>(Ids);
            string dir = Path.Combine(root, "Konten");
            if (!Directory.Exists(dir)) return labels;
            foreach (string file in Directory.EnumerateFiles(dir, "*.txt"))
            {
                if (!String.Equals(Path.GetExtension(file), ".txt", StringComparison.OrdinalIgnoreCase)) continue;
                string id = Path.GetFileNameWithoutExtension(file);
                Guid guid;
                if (Guid.TryParseExact(id, "N", out guid)) labels.Add(id, File.ReadAllText(file));
            }
            return labels;
        }

        private static string DefaultLabel(string root)
        {
            string file = Path.Combine(root, "Konten", DefaultId + ".txt");
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }

        private static string Counterpart(string id, string root, IDictionary<string, string> legacy, HashSet<string> used)
        {
            // A same-ID legacy record with a different name belongs to its original account.
            // A data directory with no label may also belong to a previous installation.
            while (used.Contains(id) || legacy.ContainsKey(id) || Directory.Exists(Path.Combine(root, "Profile", id)))
                id = Guid.NewGuid().ToString("N");
            return id;
        }

        private List<Pair> ReadPairs()
        {
            var pairs = new List<Pair>();
            if (!File.Exists(index)) return pairs;
            string[] lines = File.ReadAllLines(index);
            var desktops = new HashSet<string>(Ids);
            var clis = new HashSet<string>(Ids);
            if (lines.Length < 2 || lines[0] != Header ||
                lines[lines.Length - 1] != Checksum(String.Join("\n", lines, 0, lines.Length - 1)))
                throw InvalidIndex();
            for (int i = 1; i < lines.Length - 1; i++)
            {
                string[] fields = lines[i].Split('\t');
                Guid guid;
                if (fields.Length != 2 || fields[0].Length != 32 || fields[1].Length != 32 || !Guid.TryParseExact(fields[0], "N", out guid) ||
                    !Guid.TryParseExact(fields[1], "N", out guid) ||
                    !desktops.Add(fields[0]) || !clis.Add(fields[1])) throw InvalidIndex();
                pairs.Add(new Pair(fields[0], fields[1]));
            }
            return pairs;
        }

        private static string Checksum(string payload)
        {
            using (var hash = SHA256.Create())
                return "sha256:" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "");
        }

        private InvalidDataException InvalidIndex()
        {
            return new InvalidDataException("The Claude profile index is incomplete or invalid. Restore a backup of " + index + ".");
        }

        private static string UniqueName(string original, HashSet<string> used, HashSet<string> reserved)
        {
            if (used.Add(original)) return original;
            for (int n = 2; ; n++)
            {
                string candidate = original + " (" + n + ")";
                if (!reserved.Contains(candidate) && used.Add(candidate)) return candidate;
            }
        }
    }
}
