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

        /// <summary>True for a plain v1.2.3 release tag: the only builds that take part in updates.</summary>
        public static bool IsRelease(string tag) {
            int a, b, c;
            return TryParse(tag, out a, out b, out c);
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

    /// <summary>
    /// What a check that found a release leads to. Kept out of the tray code so the rule can
    /// be tested on its own: only the scheduled check installs, and only when automatic
    /// updates are on and the version was not skipped.
    /// </summary>
    internal static class UpdatePolicy {
        /// <summary>
        /// True when the release a check found should be installed straight away. A manual
        /// "Check now" reports what it finds and nothing else, even with automatic updates on;
        /// a skipped version is never installed.
        /// </summary>
        public static bool InstallAfterCheck(bool autoUpdate, string skippedVersion, string releaseTag, bool manualCheck) {
            if (string.IsNullOrEmpty(releaseTag)) return false;
            if (releaseTag == skippedVersion) return false;
            if (manualCheck) return false;
            return autoUpdate;
        }

        /// <summary>True when the release a check found should be announced with a balloon.</summary>
        public static bool AnnounceAfterCheck(bool autoUpdate, string skippedVersion, string releaseTag) {
            if (string.IsNullOrEmpty(releaseTag)) return false;
            if (releaseTag == skippedVersion) return false;
            return !autoUpdate;
        }
    }

    /// <summary>What one check of the feed found.</summary>
    internal sealed class UpdateCheck {
        public ReleaseInfo Release;   // a newer release that can be installed, or null
        public string NewerTag;       // a newer release that carries nothing to install, or null
        public string HtmlUrl;        // that release's page, when the feed gave one
        public string Error;          // the check itself failed; a message fit for the window

        public bool UpToDate { get { return Error == null && Release == null && NewerTag == null; } }
    }

    /// <summary>Asks GitHub for the latest release and decides whether it is newer than this build.</summary>
    internal static class UpdateChecker {
        /// <summary>
        /// Checks the feed against the running build. Never throws: a network, rate-limit or
        /// parse failure comes back as Error, worded so the Updates window can show it as it is.
        /// </summary>
        public static UpdateCheck Check(string currentVersion) {
            string json;
            try {
                json = Http.DownloadString(UpdateSource.Feed);
            } catch (Exception ex) {
                UpdateCheck failed = new UpdateCheck();
                failed.Error = Describe(ex);
                return failed;
            }
            return Classify(currentVersion, json);
        }

        /// <summary>
        /// Classifies a /releases/latest response against the running version. A release that is
        /// a draft, a prerelease, short of the exe asset or served from anywhere but github.com
        /// is newer but has nothing to install (NewerTag); one that cannot be read at all is an Error.
        /// </summary>
        public static UpdateCheck Classify(string currentVersion, string json) {
            UpdateCheck r = new UpdateCheck();
            Dictionary<string, object> root;
            ReleaseInfo rel;
            try {
                root = Json.Parse(json) as Dictionary<string, object>;
                if (root == null) throw new FormatException();
                rel = ReleaseInfo.Parse(json);
            } catch (FormatException) {
                r.Error = "the update feed returned something that is not a release.";
                return r;
            }

            object v;
            string html = root.TryGetValue("html_url", out v) && v is string ? (string)v : null;
            string tag = rel != null ? rel.Tag
                        : root.TryGetValue("tag_name", out v) && v is string ? ((string)v).Trim() : "";
            if (tag.Length == 0) {
                r.Error = "the update feed returned a release without a version.";
                return r;
            }

            if (!SemVer.IsNewer(currentVersion, tag)) return r;   // this build is current
            if (rel == null || !UpdateSource.IsAllowedUrl(rel.ExeUrl)) {
                r.NewerTag = tag;
                r.HtmlUrl = html;
                return r;
            }
            r.Release = rel;
            return r;
        }

        /// <summary>Turns a download failure into something a user can act on.</summary>
        static string Describe(Exception ex) {
            WebException we = ex as WebException;
            if (we == null) return ex.Message;
            HttpWebResponse resp = we.Response as HttpWebResponse;
            if (resp != null) {
                int code = (int)resp.StatusCode;
                if (code == 403 || code == 429)
                    return "GitHub refused the request (HTTP " + code + ", too many checks or no access). Try again later.";
                return "the update server answered HTTP " + code + " (" + resp.StatusDescription + ").";
            }
            if (we.Status == WebExceptionStatus.Timeout)
                return "the update server did not answer in time.";
            if (we.Status == WebExceptionStatus.NameResolutionFailure || we.Status == WebExceptionStatus.ConnectFailure)
                return "the update server cannot be reached. Check the internet connection.";
            return we.Message;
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

    /// <summary>What the updater is doing right now, as the Updates window shows it.</summary>
    internal enum UpdatePhase {
        Idle,          // nothing running: current, an offer, or a failure
        Checking,      // a check of the feed is in flight
        Downloading,   // the release exe is being downloaded
        Verifying,     // downloaded: checking its digest and version
        Staged,        // verified and in place; waiting for the editor to close before the swap
        Restarting     // the swap is happening: the process exits right after
    }

    /// <summary>
    /// What the Updates window renders: a snapshot TrayApp builds from its state. The window
    /// keeps none of this itself; it only draws the snapshot and reports clicks.
    /// </summary>
    internal sealed class UpdateView {
        public string CurrentVersion = "";
        public bool CanSelfUpdate;          // false for dev / non-release builds: no checks, no install
        public UpdatePhase Phase = UpdatePhase.Idle;
        public ReleaseInfo Release;         // newer release that can be installed, or null
        public string NewerTag;             // newer release with nothing to install, or null
        public string NewerHtml;            // that release's page, when known
        public string SkippedVersion = "";
        public bool AutoUpdate;
        public DateTime LastCheckUtc = DateTime.MinValue;
        public int NextCheckHours;          // whole hours to the next scheduled check; 0 = due now
        public string CheckError;           // the last check failed; a message for the window
        public string InstallError;         // the last install failed; a message for the window
        public long BytesGot, BytesTotal;
        public bool CanCancel;              // a download is running that Cancel can stop
        public bool WaitingForEditor;       // staged, but the editor is open: the swap waits for it

        public bool Skipped { get { return Release != null && Release.Tag == SkippedVersion; } }

        /// <summary>The release page to open: the offered release's, the uninstallable one's, or the list.</summary>
        public string ReleasePageUrl {
            get {
                if (Release != null && !string.IsNullOrEmpty(Release.HtmlUrl)) return Release.HtmlUrl;
                if (!string.IsNullOrEmpty(NewerHtml)) return NewerHtml;
                return "https://github.com/5im-0n/Chords/releases";
            }
        }
    }

    /// <summary>What the Updates window's controls do. TrayApp owns the state and implements this.</summary>
    internal interface IUpdateUi {
        void CheckNow();
        void Install();
        void CancelDownload();
        void Skip();
        void Unskip();
        void SetAutoUpdate(bool on);
        void OpenReleasePage();
    }
}
