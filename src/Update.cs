using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Chords {
    /// <summary>Compares release tags of the form v1.2.3. Anything else is not a release version.</summary>
    internal static class SemVer {
        static readonly Regex Strict = new Regex(@"^v?(\d+)\.(\d+)\.(\d+)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Parses "v1.2.3" (the leading v is optional). "dev", "v0.0.1-dirty" and "v1.2" do not
        /// parse: those are development builds and must never be "updated" to anything.
        /// </summary>
        public static bool TryParse(string tag, out int major, out int minor, out int patch) {
            major = minor = patch = 0;
            if (string.IsNullOrEmpty(tag)) return false;
            Match m = Strict.Match(tag.Trim());
            if (!m.Success) return false;
            return int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out major) &&
                   int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minor) &&
                   int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patch);
        }

        /// <summary>True when remote is strictly newer than current; false if either is not a plain v1.2.3 tag.</summary>
        public static bool IsNewer(string current, string remote) {
            int a, b, c, d, e, f;
            if (!TryParse(current, out a, out b, out c)) return false;
            if (!TryParse(remote, out d, out e, out f)) return false;
            if (d != a) return d > a;
            if (e != b) return e > b;
            return f > c;
        }
    }

    /// <summary>What the updater needs from one GitHub release: latest release JSON, parsed.</summary>
    internal sealed class ReleaseInfo {
        public string Tag;        // "v0.0.2"
        public string ExeUrl;     // browser_download_url of Chords-<Tag>.exe
        public string Sha256;     // the asset digest, lowercase hex without the "sha256:" prefix; null if not published
        public long Size;
        public string HtmlUrl;    // the release page, for "download it yourself" fallbacks
        public string Notes;      // the release body

        /// <summary>
        /// Parses the /releases/latest response. Returns null for drafts, prereleases and
        /// releases that do not carry the Chords-&lt;tag&gt;.exe asset: nothing installable.
        /// Throws FormatException when the JSON is not a release object.
        /// </summary>
        public static ReleaseInfo Parse(string json) {
            Dictionary<string, object> root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("the release is not a JSON object");

            object v;
            if (root.TryGetValue("draft", out v) && v is bool && (bool)v) return null;
            if (root.TryGetValue("prerelease", out v) && v is bool && (bool)v) return null;

            ReleaseInfo r = new ReleaseInfo();
            if (root.TryGetValue("tag_name", out v) && v is string) r.Tag = ((string)v).Trim();
            if (root.TryGetValue("html_url", out v) && v is string) r.HtmlUrl = (string)v;
            if (root.TryGetValue("body", out v) && v is string) r.Notes = (string)v;
            if (r.Tag.Length == 0) throw new FormatException("the release has no tag_name");

            string assetName = "Chords-" + r.Tag + ".exe";
            List<object> assets = null;
            if (root.TryGetValue("assets", out v)) assets = v as List<object>;
            if (assets != null) {
                for (int i = 0; i < assets.Count; i++) {
                    Dictionary<string, object> d = assets[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    if (!d.TryGetValue("name", out v) || !(v is string) || (string)v != assetName) continue;
                    if (d.TryGetValue("browser_download_url", out v) && v is string) r.ExeUrl = (string)v;
                    if (d.TryGetValue("size", out v) && v is double) r.Size = (long)(double)v;
                    if (d.TryGetValue("digest", out v) && v is string) r.Sha256 = Digest((string)v);
                    break;
                }
            }
            if (string.IsNullOrEmpty(r.ExeUrl)) return null;   // keep looking: this release cannot be installed
            return r;
        }

        static string Digest(string s) {
            s = (s ?? "").Trim();
            if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            return s.Length == 64 ? s.ToLowerInvariant() : null;
        }
    }

    /// <summary>Where update information comes from. The environment variables are for the tests.</summary>
    internal static class UpdateSource {
        public const string DefaultFeed = "https://api.github.com/repos/5im-0n/Chords/releases/latest";

        public static string Feed {
            get {
                string over = Environment.GetEnvironmentVariable("CHORDS_UPDATE_FEED");
                return string.IsNullOrEmpty(over) ? DefaultFeed : over;
            }
        }

        /// <summary>CHORDS_UPDATE_TEST=1 lets the tests point the updater at a local HTTP server.</summary>
        public static bool TestMode {
            get { return Environment.GetEnvironmentVariable("CHORDS_UPDATE_TEST") == "1"; }
        }

        /// <summary>Downloads are only allowed from github.com over https (loopback http in test mode).</summary>
        public static bool IsAllowedUrl(string url) {
            Uri u;
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out u)) return false;
            if (TestMode && u.Scheme == Uri.UriSchemeHttp && u.IsLoopback) return true;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            return u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The little HTTP helper the update code shares.</summary>
    internal static class Http {
        static bool _configured;

        public static void Configure() {
            if (_configured) return;
            _configured = true;
            try {
                // TLS 1.2 (+ 1.1). The enum names do not exist in .NET 4.0, so cast the numbers.
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)(768 | 3072);
            } catch { }
            try { ServicePointManager.Expect100Continue = false; } catch { }
        }

        public static HttpWebRequest Create(string url) {
            Configure();
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Chords/" + AppVersion.Display + " (+https://github.com/5im-0n/Chords)";
            req.Accept = "application/vnd.github+json, application/octet-stream";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 20000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.AllowAutoRedirect = true;
            return req;
        }

        public static string DownloadString(string url) {
            HttpWebRequest req = Create(url);
            using (WebResponse resp = req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }

    /// <summary>Asks GitHub for the latest release and decides whether it is newer than this build.</summary>
    internal static class UpdateChecker {
        /// <summary>
        /// Returns the newer release, or null when this build is current, when the release is a
        /// draft/prerelease or carries no exe, or when the download address is not on github.com.
        /// Throws on network, rate-limit and JSON errors; the caller treats that as "no update".
        /// </summary>
        public static ReleaseInfo Check(string currentVersion) {
            string json = Http.DownloadString(UpdateSource.Feed);
            ReleaseInfo rel = ReleaseInfo.Parse(json);
            if (rel == null) return null;
            if (!SemVer.IsNewer(currentVersion, rel.Tag)) return null;
            if (!UpdateSource.IsAllowedUrl(rel.ExeUrl)) return null;
            return rel;
        }
    }

    /// <summary>%APPDATA%\Chords\update.json — kept apart from chords.json, which is user-edited.</summary>
    internal sealed class UpdateSettings {
        public bool AutoUpdate;
        public DateTime LastCheckUtc = DateTime.MinValue;
        public string SkippedVersion = "";   // "Ignore this version": never offered again

        public static string FilePath {
            get { return Path.Combine(Config.FolderPath, "update.json"); }
        }

        public static UpdateSettings Load() {
            UpdateSettings s = new UpdateSettings();
            try {
                if (!File.Exists(FilePath)) return s;
                string text = File.ReadAllText(FilePath, Encoding.UTF8);
                Dictionary<string, object> root = Json.Parse(text) as Dictionary<string, object>;
                if (root == null) return s;
                object v;
                if (root.TryGetValue("autoUpdate", out v) && v is bool) s.AutoUpdate = (bool)v;
                if (root.TryGetValue("skippedVersion", out v) && v is string) s.SkippedVersion = (string)v;
                if (root.TryGetValue("lastCheckUtc", out v) && v is string) {
                    DateTime when;
                    if (DateTime.TryParse((string)v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when))
                        s.LastCheckUtc = when.ToUniversalTime();
                }
            } catch {
                // a half-written or hand-edited file falls back to the defaults
            }
            return s;
        }

        public void Save() {
            try {
                Directory.CreateDirectory(Config.FolderPath);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["autoUpdate"] = AutoUpdate;
                root["lastCheckUtc"] = LastCheckUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                root["skippedVersion"] = SkippedVersion ?? "";
                File.WriteAllText(FilePath, Json.Serialize(root), new UTF8Encoding(false));
            } catch {
                // not being able to remember the settings must not take Chords down
            }
        }
    }

    /// <summary>What the editor's update bar needs: the release on offer and what its buttons do.</summary>
    internal sealed class UpdatePrompt {
        public ReleaseInfo Release;             // the newer release on offer
        public bool AutoUpdate;                 // current "update automatically" setting
        public Action Install;                  // "Update now"
        public Action<bool> AutoUpdateChanged;  // the checkbox was toggled
        public Action Ignore;                   // "Ignore this version"
    }
}
