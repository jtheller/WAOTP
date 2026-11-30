using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JTWorks.CodeStrip
{
    internal static class OtaChecks
    {
        private sealed class Handler : HttpMessageHandler
        {
            internal byte[] Manifest, Signature, Setup;
            internal int SetupRequests;
            internal Uri Redirect;
            internal bool Stall;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
            {
                if (Stall) await Task.Delay(Timeout.Infinite, token);
                string url = req.RequestUri.AbsoluteUri; byte[] bytes;
                if (url == OtaFeed.Repo + "latest/download/update.manifest") bytes = Manifest;
                else if (url == OtaFeed.Repo + "latest/download/update.manifest.sig") bytes = Signature;
                else if (url == OtaFeed.Repo + "download/v2.3.4/WAOTP-2.3.4-Setup.exe")
                {
                    SetupRequests++;
                    if (Redirect != null) return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = Redirect } };
                    bytes = Setup;
                }
                else if (url == "https://release-assets.githubusercontent.com/example") bytes = Setup;
                else throw new Exception("Unexpected outbound request.");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            }
        }
        private static void Require(bool ok, string failure) { if (!ok) throw new Exception(failure); }
        private static void Reject(Action action)
        {
            try { action(); } catch (InvalidDataException) { return; }
            throw new Exception("Invalid update input was accepted.");
        }
        private static byte[] Sign(RSACryptoServiceProvider rsa, byte[] data) { return rsa.SignData(data, CryptoConfig.MapNameToOID("SHA256")); }
        private static async Task Run()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "WAOTP-feed-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            byte[] setup = Encoding.ASCII.GetBytes("Not an executable; offline test fixture.");
            string hash; using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(setup)).Replace("-", "").ToLowerInvariant();
            string text = "WAOTP-Update-1\nversion=2.3.4\nfile=WAOTP-2.3.4-Setup.exe\nsize=" + setup.Length + "\nsha256=" + hash + "\n";
            byte[] data = Encoding.ASCII.GetBytes(text);
            string target = Path.Combine(scratch, "WAOTP-2.3.4-Setup.exe"), unrelated = Path.Combine(scratch, "keep.txt");
            try
            {
                using (var rsa = new RSACryptoServiceProvider(3072, new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey }))
                {
                    byte[] key = Encoding.ASCII.GetBytes(rsa.ToXmlString(false)), sig = Sign(rsa, data);
                    var good = OtaRelease.Authenticate(data, sig, key);
                    Require(good.IsNewerThan(new Version(1, 99, 99, 0)) && !good.IsNewerThan(new Version(2, 3, 4, 0)) &&
                        !good.IsNewerThan(new Version(2, 4, 0)), "Version ordering or downgrade protection failed.");
                    Reject(() => OtaRelease.Authenticate(data, sig, OtaRelease.PublicKey()));
                    Reject(() => OtaRelease.Authenticate(Encoding.ASCII.GetBytes(text.Replace("2.3.4","4.3.2")), sig, key));
                    foreach (string malformed in new[] { text.Replace("WAOTP-Update-1", "HiveDesk-Update-1"), text.Replace("2.3.4","02.3.4"),
                        text.Replace("2.3.4","90000.0.1"), text.Replace("file=WAOTP-", "file=../WAOTP-"), text.Replace("2.3.4-Setup", "2.4.0-Setup"),
                        text.Replace("size=" + setup.Length, "size=33554433"), text.Replace("\n","\r\n"), text + "extra\n", text.TrimEnd('\n') })
                    {
                        byte[] bytes = Encoding.ASCII.GetBytes(malformed);
                        Reject(() => OtaRelease.Authenticate(bytes, Sign(rsa, bytes), key));
                    }
                    var h = new Handler { Manifest = data, Signature = sig, Setup = setup };
                    using (var feed = new OtaFeed(h, scratch, key))
                    {
                        var release = await feed.Check(CancellationToken.None);
                        h.Redirect = new Uri("https://release-assets.githubusercontent.com/example");
                        Require(await feed.Stage(release, CancellationToken.None) == target, "Wrong cache location.");
                        using (var locked = release.OpenVerified(target))
                        {
                            bool denied = false;
                            try { using (File.Open(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { } } catch (IOException) { denied = true; }
                            Require(denied, "Package verification left the file writable.");
                        }
                        await feed.Stage(release, CancellationToken.None);
                        Require(h.SetupRequests == 1, "Valid cache was downloaded again.");
                        File.WriteAllText(target, "corrupt cache");
                        await feed.Stage(release, CancellationToken.None);
                        Require(h.SetupRequests == 2, "Corrupt cache was not replaced.");
                        File.Delete(target);
                        foreach (string url in new[] { "http://github.com/jtheller/WAOTP/releases/test", "https://example.test/file", "https://github.com/other/repo" })
                        {
                            h.Redirect = new Uri(url);
                            Reject(() => feed.Stage(release, CancellationToken.None).GetAwaiter().GetResult());
                        }
                        h.Redirect = null; h.Setup = new byte[setup.Length];
                        Reject(() => feed.Stage(release, CancellationToken.None).GetAwaiter().GetResult());
                        h.Setup = new byte[setup.Length - 1];
                        Reject(() => feed.Stage(release, CancellationToken.None).GetAwaiter().GetResult());
                        Require(!File.Exists(target) && Directory.GetFiles(scratch, "*.part").Length == 0, "Failed payload left an executable or partial download.");
                        h.Setup = setup; await feed.Stage(release, CancellationToken.None);
                        File.WriteAllText(unrelated, "keep"); feed.Prune(good.Version);
                        Require(File.Exists(target), "Prune removed the pending package."); feed.Prune(null);
                        Require(!File.Exists(target) && File.Exists(unrelated), "Cache cleanup touched the wrong files.");
                        h.Stall = true; bool cancelled = false;
                        using (var ct = new CancellationTokenSource(40))
                            try { await feed.Check(ct.Token); } catch (OperationCanceledException) { cancelled = true; }
                        Require(cancelled, "A cancelled request did not stop.");
                    }
                }
            }
            finally { File.Delete(target); File.Delete(unrelated); Directory.Delete(scratch); }
        }
        public static int Main()
        {
            try { Run().GetAwaiter().GetResult(); Console.WriteLine("OTA: trust pin, signed format, version ordering, redirects, cancellation, payload validation and cache verified."); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
