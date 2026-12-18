using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WmfCapGuardApp
{
    internal sealed class ReleaseInfo
    {
        public string Tag;
        public string Version;
        public string DownloadUrl;
        public string PageUrl;
    }

    /// <summary>从 GitHub Releases 检查新版本并下载更新。</summary>
    internal static class Updater
    {
        public const string CurrentVersion = "1.2.0";
        private const string Repo = "QPONH/Instant-Replay-Compatible-apple-music";
        private const string ReleasesPage = "https://github.com/" + Repo + "/releases";
        private const string ApiLatest = "https://api.github.com/repos/" + Repo + "/releases/latest";
        private const string AtomUrl = "https://github.com/" + Repo + "/releases.atom";

        private sealed class TimedWebClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest request = base.GetWebRequest(address);
                if (request != null) request.Timeout = 15000;
                return request;
            }
        }

        private static void EnsureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
            }
            catch { }
        }

        private static string HttpGet(string url)
        {
            EnsureTls();
            using (var client = new TimedWebClient())
            {
                client.Encoding = Encoding.UTF8;
                client.Headers[HttpRequestHeader.UserAgent] = "WmfCapGuard-Updater/" + CurrentVersion;
                client.Headers[HttpRequestHeader.Accept] =
                    "application/vnd.github+json, application/atom+xml, text/html";
                return client.DownloadString(url);
            }
        }

        public static ReleaseInfo Check()
        {
            string apiError = null;
            try { return FromApi(HttpGet(ApiLatest)); }
            catch (Exception ex) { apiError = ex.Message; }
            try { return FromAtom(HttpGet(AtomUrl)); }
            catch (Exception ex)
            {
                throw new Exception("无法获取 GitHub 发布信息：" + ex.Message +
                    (apiError != null ? "（API: " + apiError + "）" : ""));
            }
        }

        internal static ReleaseInfo FromApi(string json)
        {
            Match tagMatch = Regex.Match(json, @"""tag_name""\s*:\s*""([^""]+)""");
            if (!tagMatch.Success) throw new Exception("GitHub API 返回格式异常");
            string tag = tagMatch.Groups[1].Value;
            string url = null;
            MatchCollection urls = Regex.Matches(json, @"""browser_download_url""\s*:\s*""([^""]+)""");
            foreach (Match m in urls)
            {
                string candidate = m.Groups[1].Value;
                if (FileNameOf(candidate).Equals("WmfCapGuard.exe", StringComparison.OrdinalIgnoreCase))
                { url = candidate; break; }
            }
            if (url == null)
            {
                foreach (Match m in urls)
                {
                    string candidate = m.Groups[1].Value;
                    if (FileNameOf(candidate).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    { url = candidate; break; }
                }
            }
            if (url == null) url = DownloadUrlFor(tag);
            return MakeInfo(tag, url);
        }

        internal static ReleaseInfo FromAtom(string atom)
        {
            Regex rx = new Regex(@"href=""https://github\.com/" + Regex.Escape(Repo) +
                @"/releases/tag/([^""]+)""");
            string bestTag = null;
            foreach (Match m in rx.Matches(atom))
            {
                string tag = Uri.UnescapeDataString(m.Groups[1].Value);
                if (bestTag == null || CompareVersions(VersionOf(tag), VersionOf(bestTag)) > 0)
                    bestTag = tag;
            }
            if (bestTag == null) throw new Exception("未找到任何 release");
            string url = null;
            try
            {
                string html = HttpGet(ReleasesPage + "/expanded_assets/" + Uri.EscapeDataString(bestTag));
                Regex assetRx = new Regex(@"href=""(/[^""]*/releases/download/[^""]+)""");
                foreach (Match m in assetRx.Matches(html))
                {
                    string candidate = "https://github.com" + m.Groups[1].Value;
                    if (FileNameOf(candidate).Equals("WmfCapGuard.exe", StringComparison.OrdinalIgnoreCase))
                    { url = candidate; break; }
                }
                if (url == null)
                {
                    foreach (Match m in assetRx.Matches(html))
                    {
                        string candidate = "https://github.com" + m.Groups[1].Value;
                        if (FileNameOf(candidate).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        { url = candidate; break; }
                    }
                }
            }
            catch { }
            if (url == null) url = DownloadUrlFor(bestTag);
            return MakeInfo(bestTag, url);
        }

        private static ReleaseInfo MakeInfo(string tag, string url)
        {
            return new ReleaseInfo
            {
                Tag = tag,
                Version = VersionOf(tag),
                DownloadUrl = url,
                PageUrl = ReleasesPage + "/tag/" + Uri.EscapeDataString(tag)
            };
        }

        private static string DownloadUrlFor(string tag)
        {
            return "https://github.com/" + Repo + "/releases/download/" +
                Uri.EscapeDataString(tag) + "/WmfCapGuard.exe";
        }

        private static string FileNameOf(string url)
        {
            try
            {
                int q = url.IndexOf('?');
                if (q >= 0) url = url.Substring(0, q);
                int slash = url.LastIndexOf('/');
                return slash >= 0 ? url.Substring(slash + 1) : url;
            }
            catch { return ""; }
        }

        internal static string VersionOf(string text)
        {
            if (text == null) return "";
            Match m = Regex.Match(text, @"\d+(\.\d+)*");
            return m.Success ? m.Value : text.Trim();
        }

        internal static int CompareVersions(string a, string b)
        {
            string[] pa = VersionOf(a).Split('.');
            string[] pb = VersionOf(b).Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int x = 0, y = 0;
                if (i < pa.Length) int.TryParse(pa[i], out x);
                if (i < pb.Length) int.TryParse(pb[i], out y);
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        public static bool IsNewer(string latest, string current)
        {
            return CompareVersions(latest, current) > 0;
        }

        public static void Download(string url, string destination)
        {
            EnsureTls();
            using (var client = new TimedWebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "WmfCapGuard-Updater/" + CurrentVersion;
                client.DownloadFile(url, destination);
            }
            ValidateExe(destination);
        }

        private static void ValidateExe(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 20480) throw new Exception("下载的文件大小异常");
            using (var fs = File.OpenRead(path))
            {
                int b0 = fs.ReadByte();
                int b1 = fs.ReadByte();
                if (b0 != 'M' || b1 != 'Z') throw new Exception("下载的文件不是有效的程序");
            }
        }

        /// <summary>用下载的新 exe 替换当前程序并安排重启。</summary>
        public static void ApplyUpdate(string downloadedExe)
        {
            string target = Process.GetCurrentProcess().MainModule.FileName;
            string staged = target + ".new";
            string old = target + ".old";
            ValidateExe(downloadedExe);
            File.Copy(downloadedExe, staged, true);
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(target, old);
                File.Move(staged, target);
                Program.RestartAfterExit = target;
                return;
            }
            catch (Exception ex)
            {
                TryDelete(staged);
                Guard.Log("update: rename failed, fallback script: " + ex.Message);
                ApplyViaScript(target, downloadedExe);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void ApplyViaScript(string target, string downloadedExe)
        {
            string script = Path.Combine(Path.GetTempPath(), "wmfcapguard-update.ps1");
            string pid = Process.GetCurrentProcess().Id.ToString();
            string body =
                "$ErrorActionPreference = 'SilentlyContinue'\n" +
                "Wait-Process -Id " + pid + " -Timeout 30\n" +
                "Start-Sleep -Milliseconds 400\n" +
                "for ($i = 0; $i -lt 40; $i++) {\n" +
                "  Remove-Item -LiteralPath '" + PsQuote(target + ".old") + "' -Force\n" +
                "  Move-Item -LiteralPath '" + PsQuote(target) + "' -Destination '" + PsQuote(target + ".old") + "' -Force\n" +
                "  Copy-Item -LiteralPath '" + PsQuote(downloadedExe) + "' -Destination '" + PsQuote(target) + "' -Force -ErrorAction Stop\n" +
                "  Start-Process -FilePath '" + PsQuote(target) + "'\n" +
                "  break\n" +
                "}\n" +
                "Remove-Item -LiteralPath $PSCommandPath -Force\n";
            File.WriteAllText(script, body, Encoding.UTF8);
            Process.Start(new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"")
            { UseShellExecute = false, CreateNoWindow = true });
            Program.RestartAfterExit = null;
        }

        private static string PsQuote(string s) { return s.Replace("'", "''"); }
    }
}
