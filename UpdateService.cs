using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopProfiles
{
    internal sealed class UpdateRelease
    {
        internal readonly Version Version;
        internal readonly string Tag;
        internal readonly long Size;
        internal readonly string Sha256;

        internal UpdateRelease(Version version, long size, string sha256)
        {
            Version = version;
            Tag = "v" + version.ToString(3);
            Size = size;
            Sha256 = sha256;
        }
    }

    internal static class UpdateService
    {
        private const string LatestApi = "https://api.github.com/repos/Real-TTX/ClaudeProfileLauncher/releases/latest";
        private const string DownloadBase = "https://github.com/Real-TTX/ClaudeProfileLauncher/releases/download/";
        internal const string SetupName = "ClaudeProfileLauncher-Setup.exe";
        private const long MaxSetupBytes = 128L * 1024 * 1024;
        private const int MaxMetadataBytes = 1024 * 1024;
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            // This app also runs with legacy .NET Framework protocol defaults.
            Credentials = null, SslProtocols = SslProtocols.Tls12
        }) { Timeout = Timeout.InfiniteTimeSpan };

        internal static Task<UpdateRelease> CheckAsync(Version current, CancellationToken token)
        {
            if (current == null) throw new ArgumentNullException("current");
            return WithTimeout(async cancellation =>
            {
                using (var response = await GetAsync(new Uri(LatestApi), true, cancellation).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    EnsureSuccess(response);
                    if (response.Content.Headers.ContentLength > MaxMetadataBytes)
                        throw new InvalidDataException("The update metadata exceeds the size limit.");
                    using (cancellation.Register(response.Dispose))
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var metadata = new MemoryStream())
                    {
                        byte[] buffer = new byte[16384];
                        int count;
                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancellation).ConfigureAwait(false)) > 0)
                        {
                            if (metadata.Length + count > MaxMetadataBytes)
                                throw new InvalidDataException("The update metadata exceeds the size limit.");
                            metadata.Write(buffer, 0, count);
                        }
                        cancellation.ThrowIfCancellationRequested();
                        metadata.Position = 0;
                        return ParseRelease(metadata, current);
                    }
                }
            }, TimeSpan.FromSeconds(25), token);
        }

        internal static UpdateRelease ParseRelease(Stream json, Version current)
        {
            ReleaseInfo info;
            try
            {
                info = (ReleaseInfo)new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(json);
            }
            catch (SerializationException error)
            {
                throw new InvalidDataException("GitHub returned invalid release metadata.", error);
            }
            if (info == null) throw new InvalidDataException("GitHub returned empty release metadata.");
            Version version;
            string tag = info.Tag;
            if (info.Draft || info.Prerelease || String.IsNullOrEmpty(tag) || tag[0] != 'v' ||
                !Version.TryParse(tag.Substring(1), out version) || version.Build < 0 || version.Revision >= 0 ||
                tag != "v" + version.ToString(3) || !IsNewer(version, current)) return null;

            var matches = (info.Assets ?? new AssetInfo[0]).Where(a => a != null && a.Name == SetupName).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException("The new release does not contain exactly one " + SetupName + ".");
            var asset = matches[0];
            if (asset.State != "uploaded" || asset.Url != AssetUrl(tag) || asset.Size <= 0 || asset.Size > MaxSetupBytes)
                throw new InvalidDataException("GitHub reported an unexpected setup asset, download address or size.");
            if (asset.Digest == null || !asset.Digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                asset.Digest.Length != 71 || !asset.Digest.Substring(7).All(Uri.IsHexDigit))
                throw new InvalidDataException("GitHub did not provide a valid SHA-256 digest for the setup file.");
            return new UpdateRelease(version, asset.Size, asset.Digest.Substring(7).ToLowerInvariant());
        }

        private static bool IsNewer(Version candidate, Version current)
        {
            return candidate > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
        }

        private static string AssetUrl(string tag)
        {
            return DownloadBase + tag + "/" + SetupName;
        }

        internal static Task<string> DownloadAsync(UpdateRelease release, IProgress<int> progress, CancellationToken token)
        {
            if (release == null) throw new ArgumentNullException("release");
            if (!IsNewer(release.Version, typeof(UpdateService).Assembly.GetName().Version))
                throw new InvalidOperationException("The running version already includes this update.");

            return WithTimeout(async cancellation =>
            {
                using (var response = await GetAsync(new Uri(AssetUrl(release.Tag)), false, cancellation).ConfigureAwait(false))
                {
                    EnsureSuccess(response);
                    long? length = response.Content.Headers.ContentLength;
                    if (length.HasValue && length.Value != release.Size)
                        throw new InvalidDataException("The download size differs from the release metadata.");
                    using (cancellation.Register(response.Dispose))
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        string updates = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "DesktopProfiles", "Updates");
                        return await SaveVerifiedAsync(release, input, updates, progress, cancellation).ConfigureAwait(false);
                    }
                }
            }, TimeSpan.FromMinutes(4), token);
        }

        internal static async Task<string> SaveVerifiedAsync(UpdateRelease release, Stream body, string updatesDirectory,
            IProgress<int> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (release.Size <= 0 || release.Size > MaxSetupBytes) throw new InvalidDataException("Invalid download size.");
            string attempt = Path.Combine(updatesDirectory, Guid.NewGuid().ToString("N"));
            string final = Path.Combine(attempt, SetupName);
            string part = final + ".part";
            Directory.CreateDirectory(attempt);
            try
            {
                if (progress != null) progress.Report(0);
                using (var hash = SHA256.Create())
                using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    byte[] buffer = new byte[65536];
                    long received = 0;
                    int count, previousPercent = 0;
                    while ((count = await body.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        received += count;
                        if (received > release.Size) throw new InvalidDataException("The download exceeds its published size.");
                        hash.TransformBlock(buffer, 0, count, buffer, 0);
                        await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                        int percent = (int)Math.Min(99, received * 100 / release.Size);
                        if (progress != null && percent > previousPercent) progress.Report(percent);
                        previousPercent = percent;
                    }
                    token.ThrowIfCancellationRequested();
                    if (received != release.Size) throw new InvalidDataException("The setup download is incomplete.");
                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    if (!String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), release.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The setup file does not match GitHub's SHA-256 digest.");
                    await output.FlushAsync(token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                File.Move(part, final);
                if (progress != null) progress.Report(100);
                token.ThrowIfCancellationRequested();
                return final;
            }
            catch
            {
                File.Delete(part);
                File.Delete(final);
                Directory.Delete(attempt, false);
                throw;
            }
        }

        internal static bool IsAssetRedirectAllowed(Uri target)
        {
            if (target == null || !target.IsAbsoluteUri || target.Scheme != Uri.UriSchemeHttps ||
                target.Port != 443 || target.UserInfo.Length != 0 || target.Fragment.Length != 0) return false;
            return target.IdnHost == "release-assets.githubusercontent.com" || target.IdnHost == "objects.githubusercontent.com" ||
                target.IdnHost == "github-releases.githubusercontent.com";
        }

        private static async Task<HttpResponseMessage> GetAsync(Uri uri, bool metadata, CancellationToken token)
        {
            for (int redirects = 0; ; redirects++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    request.Headers.UserAgent.ParseAdd("ClaudeProfileLauncher-Updater/1.0");
                    if (metadata) request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    int code = (int)response.StatusCode;
                    if (code != 301 && code != 302 && code != 303 && code != 307 && code != 308) return response;
                    using (response)
                    {
                        Uri next;
                        var location = response.Headers.Location;
                        if (metadata || redirects >= 4 || location == null || !Uri.TryCreate(uri, location, out next) ||
                            !IsAssetRedirectAllowed(next))
                            throw new InvalidDataException("GitHub returned an unexpected update redirect.");
                        uri = next;
                    }
                }
            }
        }

        private static void EnsureSuccess(HttpResponseMessage response)
        {
            if (response.StatusCode == HttpStatusCode.OK) return;
            int code = (int)response.StatusCode;
            System.Collections.Generic.IEnumerable<string> remaining;
            if (code == 429 || (code == 403 && (response.Headers.RetryAfter != null ||
                (response.Headers.TryGetValues("X-RateLimit-Remaining", out remaining) && remaining.Contains("0")))))
                throw new IOException("GitHub's request limit was reached. Try checking for updates again later.");
            throw new IOException("GitHub returned HTTP " + code + ". Check your connection or try again later.");
        }

        private static async Task<T> WithTimeout<T>(Func<CancellationToken, Task<T>> action, TimeSpan timeout, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                linked.CancelAfter(timeout);
                try { return await action(linked.Token).ConfigureAwait(false); }
                catch (Exception error)
                {
                    token.ThrowIfCancellationRequested();
                    if (linked.IsCancellationRequested)
                        throw new TimeoutException("GitHub did not respond in time. Try again when the connection is stable.", error);
                    if (error is HttpRequestException)
                        throw new IOException("Could not reach GitHub. Check your internet connection and proxy settings.", error);
                    throw;
                }
            }
        }

        [DataContract]
        private sealed class ReleaseInfo
        {
            [DataMember(Name = "tag_name", IsRequired = true)] public string Tag { get; set; }
            [DataMember(Name = "draft", IsRequired = true)] public bool Draft { get; set; }
            [DataMember(Name = "prerelease", IsRequired = true)] public bool Prerelease { get; set; }
            [DataMember(Name = "assets")] public AssetInfo[] Assets { get; set; }
        }

        [DataContract]
        private sealed class AssetInfo
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "state")] public string State { get; set; }
            [DataMember(Name = "size")] public long Size { get; set; }
            [DataMember(Name = "digest")] public string Digest { get; set; }
            [DataMember(Name = "browser_download_url")] public string Url { get; set; }
        }
    }
}
