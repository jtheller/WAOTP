using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace JTWorks.CodeStrip
{
    internal sealed class OtaRelease
    {
        internal const int MaxSetup = 32 * 1024 * 1024;
        internal readonly Version Version;
        internal readonly string FileName, Hash;
        internal readonly long Size;
        private OtaRelease(Version version, long size, string hash)
        {
            Version = version; FileName = "WAOTP-" + version + "-Setup.exe"; Size = size; Hash = hash;
        }
        internal static byte[] PublicKey()
        {
            using (var stream = typeof(OtaRelease).Assembly.GetManifestResourceStream("WAOTP.Update.PublicKey"))
            using (var buf = new MemoryStream()) { stream.CopyTo(buf); return buf.ToArray(); }
        }
        internal static OtaRelease Authenticate(byte[] data, byte[] signature, byte[] publicKey)
        {
            if (data.Length == 0 || data.Length > 1024 || signature.Length != 384) throw new InvalidDataException("Invalid signed metadata.");
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey }))
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(Encoding.ASCII.GetString(publicKey));
                if (rsa.KeySize != 3072 || !rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), signature))
                    throw new InvalidDataException("Invalid WAOTP release signature.");
            }
            // Only after signature verification: exact schema, LF, canonical three-part
            // versions, byte count and filename. No URLs or commands in the manifest.
            var match = Regex.Match(Encoding.ASCII.GetString(data),
                @"\AWAOTP-Update-1\nversion=([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\nfile=(WAOTP-[0-9.]+-Setup\.exe)\nsize=([1-9][0-9]{0,7})\nsha256=([0-9a-f]{64})\n\z", RegexOptions.CultureInvariant);
            Version version; long size;
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version) || version.ToString() != match.Groups[1].Value ||
                version.Major > 65535 || version.Minor > 65535 || version.Build > 65535 ||
                !Int64.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size > MaxSetup)
                throw new InvalidDataException("Invalid WAOTP manifest.");
            var release = new OtaRelease(version, size, match.Groups[4].Value);
            if (match.Groups[2].Value != release.FileName) throw new InvalidDataException("Unexpected release file.");
            return release;
        }
        internal bool IsNewerThan(Version local)
        {
            return Version.CompareTo(new Version(local.Major, local.Minor, Math.Max(0, local.Build))) > 0;
        }
        // Hold this handle through CreateProcess, denying writes and renames between
        // the final comparison and execution.
        internal FileStream OpenVerified(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Invalid cached file.");
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (file.Length != Size) throw new InvalidDataException("Incorrect update size.");
                using (var sha = SHA256.Create())
                    if (!BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").Equals(Hash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Incorrect update digest.");
                return file;
            }
            catch { file.Dispose(); throw; }
        }
    }

    internal sealed class OtaFeed : IDisposable
    {
        internal const string Repo = "https://github.com/jtheller/WAOTP/releases/";
        private readonly HttpClient http;
        private readonly string cache;
        private readonly byte[] publicKey;
        internal OtaFeed() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JTWorks", "WAOTP", "Updates")) { }
        internal OtaFeed(string cache) : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false }, cache, OtaRelease.PublicKey())
        {
            if ((int)ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }
        // Tests use an in-memory handler and an independent fixture signer. The
        // application has no command-line, preference or environment feed override.
        internal OtaFeed(HttpMessageHandler handler, string cache, byte[] publicKey)
        {
            this.cache = cache; this.publicKey = publicKey;
            http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WAOTP-Updater/1");
        }
        private static bool Allowed(Uri uri)
        {
            if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
            string host = uri.IdnHost.ToLowerInvariant();
            return (host == "github.com" && uri.AbsolutePath.StartsWith("/jtheller/WAOTP/releases/", StringComparison.OrdinalIgnoreCase)) ||
                host == "release-assets.githubusercontent.com" || host == "objects.githubusercontent.com" || host == "github-releases.githubusercontent.com";
        }

        private async Task Fetch(Uri uri, Stream dest, long limit, bool exact, CancellationToken token)
        {
            for (int hops = 0; hops <= 5; hops++)
            {
                if (!Allowed(uri)) throw new InvalidDataException("Untrusted update host.");
                using (var req = new HttpRequestMessage(HttpMethod.Get, uri))
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    int status = (int)resp.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        if (resp.Headers.Location == null) throw new InvalidDataException("Invalid release redirect.");
                        uri = new Uri(uri, resp.Headers.Location); continue;
                    }
                    resp.EnsureSuccessStatusCode();
                    if (resp.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("Incomplete release response.");
                    long? length = resp.Content.Headers.ContentLength;
                    if (length.HasValue && (length > limit || (exact && length != limit))) throw new InvalidDataException("Invalid release length.");
                    using (var source = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (token.Register(source.Dispose)) // .NET Framework can ignore a token during a stalled socket read.
                    {
                        byte[] buf = new byte[16384]; int got; long total = 0;
                        while ((got = await source.ReadAsync(buf, 0, buf.Length, token).ConfigureAwait(false)) != 0)
                        {
                            if ((total += got) > limit) throw new InvalidDataException("Release exceeds its size limit.");
                            await dest.WriteAsync(buf, 0, got, token).ConfigureAwait(false);
                        }
                        if ((exact && total != limit) || (length.HasValue && total != length)) throw new InvalidDataException("Truncated release.");
                    }
                    return;
                }
            }
            throw new InvalidDataException("Too many release redirects.");
        }

        internal async Task<OtaRelease> Check(CancellationToken token)
        {
            using (var data = new MemoryStream())
            using (var signature = new MemoryStream())
            {
                // A publication racing the two aliases can at worst fail signature
                // verification. Always pin the subsequent installer GET to its tag.
                await Fetch(new Uri(Repo + "latest/download/update.manifest"), data, 1024, false, token).ConfigureAwait(false);
                await Fetch(new Uri(Repo + "latest/download/update.manifest.sig"), signature, 384, true, token).ConfigureAwait(false);
                return OtaRelease.Authenticate(data.ToArray(), signature.ToArray(), publicKey);
            }
        }

        internal async Task<string> Stage(OtaRelease release, CancellationToken token)
        {
            Directory.CreateDirectory(cache);
            if ((File.GetAttributes(cache) & FileAttributes.ReparsePoint) != 0) throw new IOException("Invalid update cache.");
            string target = Path.Combine(cache, release.FileName);
            if (File.Exists(target))
            {
                try { using (release.OpenVerified(target)) return target; }
                catch (InvalidDataException) { File.Delete(target); }
            }
            string temp = Path.Combine(cache, "waotp-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, true))
                    await Fetch(new Uri(Repo + "download/v" + release.Version + "/" + release.FileName), file, release.Size, true, token).ConfigureAwait(false);
                using (release.OpenVerified(temp)) { }
                token.ThrowIfCancellationRequested();
                File.Move(temp, target);
                return target;
            }
            finally { TryDelete(temp); }
        }

        internal void Prune(Version keep)
        {
            try
            {
                if (!Directory.Exists(cache) || (File.GetAttributes(cache) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string file in Directory.EnumerateFiles(cache))
                {
                    string name = Path.GetFileName(file);
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                    var m = Regex.Match(name, @"\AWAOTP-(\d{1,5}\.\d{1,5}\.\d{1,5})-Setup\.exe\z", RegexOptions.CultureInvariant);
                    Version version;
                    if ((m.Success && Version.TryParse(m.Groups[1].Value, out version) && version != keep) ||
                        (Regex.IsMatch(name, @"\Awaotp-[0-9a-f]{32}\.part\z") && File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1)))
                        TryDelete(file);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private static void TryDelete(string file) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        public void Dispose() { http.Dispose(); }
    }
}
