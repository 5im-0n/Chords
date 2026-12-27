using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Chords {
    /// <summary>
    /// The tray icon and its right-click menu: edit chords, open the config file, run at startup,
    /// close — and the Updates window, which it owns and feeds.
    /// </summary>
    internal sealed class TrayApp : ApplicationContext, IUpdateUi {
        readonly NotifyIcon _icon;
        readonly Expander _expander;
        readonly ToolStripMenuItem _miStartup;
        readonly ToolStripMenuItem _miUpdates;
        readonly Timer _reloadTimer;
        readonly Timer _progressTimer;
        Config _config;
        bool _iconDisposed;
        bool _editing;
        DateTime _lastWrite;
        long _lastLength;

        // Updates: a once-a-day check (and "Check now") on a worker thread, an install on a
        // worker thread, and the swap itself on the UI thread (the 1 s timer below is the pump
        // for all of it). Everything the workers touch lives in _upd behind _updateGate; the
        // UI thread reads snapshots of it to render the Updates window.
        static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);
        static readonly bool CanSelfUpdate = SemVer.IsRelease(AppVersion.Display);
        readonly UpdateSettings _updateSettings;
        readonly UpdateState _upd = new UpdateState();
        readonly object _updateGate = new object();
        UpdateForm _updateWindow;    // the open Updates window, if any (UI thread only)
        bool _balloonIsUpdate;       // the balloon on screen is the "update available" one

        /// <summary>What the workers and the UI thread share, all of it guarded by _updateGate.</summary>
        sealed class UpdateState {
            public bool Checking;
            public bool Installing;
            public bool Staged;               // the new exe is in place as Chords.exe.new
            public UpdatePhase Phase = UpdatePhase.Idle;
            public ReleaseInfo Found;         // newer installable release from the last check (maybe skipped)
            public string NewerTag;           // newer release that carries nothing to install
            public string NewerHtml;
            public string CheckError;         // the last check failed
            public string InstallError;       // the last install failed
            public long Got, Total;           // download progress
            public bool FromWindow;           // this download was started by the window's Install button
            public bool CancelRequested;
            public bool Announce;             // a new offer the user has not been told about yet
        }

        public TrayApp() {
            _config = Config.Load();
            _updateSettings = UpdateSettings.Load();
            RememberConfigFile();

            _expander = new Expander(_config);
            string hookError = null;
            try { _expander.Install(); } catch (Exception ex) { hookError = ex.Message; }

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miEdit = new ToolStripMenuItem("Edit chords\u2026");
            miEdit.Click += OnEdit;
            ToolStripMenuItem miConfig = new ToolStripMenuItem("Open config file");
            miConfig.Click += OnOpenConfig;
            _miUpdates = new ToolStripMenuItem("Updates\u2026");
            _miUpdates.Click += OnUpdatesClick;
            _miStartup = new ToolStripMenuItem("Run at startup");
            _miStartup.Click += OnStartupClick;
            ToolStripMenuItem miClose = new ToolStripMenuItem("Close");
            miClose.Click += OnCloseClick;
            menu.Items.Add(miEdit);
            menu.Items.Add(miConfig);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miUpdates);
            menu.Items.Add(_miStartup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miClose);
            menu.Opening += delegate {
                _miStartup.Checked = Autostart.IsEnabled();
                UpdateMenuText();
            };

            // Edits made in the external editor are picked up without a restart.
            _reloadTimer = new Timer();
            _reloadTimer.Interval = 1000;
            _reloadTimer.Tick += OnReloadTick;
            _reloadTimer.Start();

            // Faster redraw while bytes are moving, so the progress bar is worth showing.
            _progressTimer = new Timer();
            _progressTimer.Interval = 100;
            _progressTimer.Tick += delegate { RenderUpdateWindow(); };

            _icon = new NotifyIcon();
            _icon.Icon = AppIcon.Get();
            string tip = "Chords " + AppVersion.Display + " \u2014 text expander";
            _icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;   // NotifyIcon.Text is limited to 63 chars
            _icon.ContextMenuStrip = menu;
            _icon.DoubleClick += OnEdit;
            _icon.BalloonTipClicked += OnBalloonClick;
            _icon.BalloonTipClosed += delegate { _balloonIsUpdate = false; };
            _icon.Visible = true;

            if (_config.LoadError != null) {
                MessageBox.Show(_config.LoadError, "Chords", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            } else if (_config.FirstRun) {
                // ToolTipIcon.None: on Windows 10/11 the balloon is a toast that shows the NotifyIcon's
                // icon (the Chords "C"); Info/Warning/Error would replace it with the generic glyph.
                _balloonIsUpdate = false;
                _icon.ShowBalloonTip(4000, "Chords is running",
                    "Right-click the icon in the notification area to edit chords, enable auto-start or close it.",
                    ToolTipIcon.None);
            }
            if (hookError != null) {
                MessageBox.Show("Chords could not install the keyboard hook and will not expand text.\r\n\r\n" + hookError,
                    "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ------------------------------------------------------------------ menu handlers

        void OnEdit(object sender, EventArgs e) {
            if (_editing) return;        // never open a second, nested editor
            _editing = true;
            _expander.Enabled = false;   // do not expand while the editor has focus
            try {
                using (EditorForm f = new EditorForm(_config)) {
                    f.ShowDialog();
                    if (f.Saved && f.Result != null) {
                        try {
                            f.Result.Save();
                            RememberConfigFile();      // our own write: no need to reload it
                            _config = f.Result;
                            _expander.SetConfig(_config);
                        } catch (Exception ex) {
                            MessageBox.Show("Could not save the chords file.\r\n\r\n" + ex.Message,
                                "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            } finally {
                _expander.Enabled = true;
                _editing = false;
                UpdateTick();   // an install that was waiting for the editor can go ahead now
            }
        }

        void OnUpdatesClick(object sender, EventArgs e) {
            ShowUpdateWindow();
        }

        /// <summary>
        /// The update balloon opens the Updates window; the first-run greeting opens the editor.
        /// </summary>
        void OnBalloonClick(object sender, EventArgs e) {
            if (_balloonIsUpdate) {
                _balloonIsUpdate = false;
                ShowUpdateWindow();
            } else {
                OnEdit(sender, e);
            }
        }

        void OnOpenConfig(object sender, EventArgs e) {
            try {
                if (!File.Exists(Config.FilePath)) _config.Save();   // recreate it if it was deleted
                Process.Start(Config.FilePath);                       // ShellExecute: the default .json handler
            } catch (Exception ex) {
                MessageBox.Show("Could not open " + Config.FilePath + "\r\n\r\n" + ex.Message +
                                "\r\n\r\nIf no program is associated with .json files, open the file manually.",
                    "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ------------------------------------------------------------------ reloading the config file

        void RememberConfigFile() {
            try {
                FileInfo fi = new FileInfo(Config.FilePath);
                if (fi.Exists) {
                    _lastWrite = fi.LastWriteTimeUtc;
                    _lastLength = fi.Length;
                } else {
                    _lastWrite = DateTime.MinValue;
                    _lastLength = -1;
                }
            } catch { }
        }

        void OnReloadTick(object sender, EventArgs e) {
            UpdateTick();           // checks, installs and the final swap run on their own schedule
            if (_editing) return;   // never swap the config out from under the editor
            try {
                FileInfo fi = new FileInfo(Config.FilePath);
                if (!fi.Exists) return;
                DateTime write = fi.LastWriteTimeUtc;
                long length = fi.Length;
                if (write == _lastWrite && length == _lastLength) return;

                _lastWrite = write;
                _lastLength = length;

                Config fresh = Config.Load();
                if (fresh.LoadError != null) return;   // half-written or invalid JSON: keep what we have
                _config = fresh;
                _expander.SetConfig(fresh);
            } catch {
                // keep the current chords on any I/O problem; the next change will be retried
            }
        }

        // ------------------------------------------------------------------ updates

        /// <summary>
        /// Runs on the UI thread once a second: picks up what the workers did, starts the daily
        /// check, performs the swap once an install is staged and no editor is open, and keeps
        /// the Updates window and the tray menu in step.
        /// </summary>
        void UpdateTick() {
            RemoveOldExe();

            bool staged, announce, busy;
            ReleaseInfo offer;
            lock (_updateGate) {
                staged = _upd.Staged;
                announce = _upd.Announce;
                offer = _upd.Found;
                _upd.Announce = false;
                busy = _upd.Phase == UpdatePhase.Downloading || _upd.Phase == UpdatePhase.Verifying;
            }

            if (announce && offer != null && _updateWindow == null) {
                // Only when auto-update is off: with it on the install is under way and stays
                // silent. None, not Info: the toast then shows the Chords icon rather than the
                // standard info glyph.
                _balloonIsUpdate = true;
                _icon.ShowBalloonTip(8000, "Chords " + offer.Tag + " is available",
                    "Click here to open the Updates window.", ToolTipIcon.None);
            }

            if (staged && !_editing) {
                lock (_updateGate) { _upd.Phase = UpdatePhase.Restarting; }
                RenderUpdateWindow();
                SwapAndRestart();
                return;
            }

            // One check a day, the first one right after start. A check that is due does not
            // wait for an offer already on screen: with auto-update on, that check is what
            // installs it. A check already running or an install in flight makes this a no-op.
            if (CanSelfUpdate && DateTime.UtcNow - _updateSettings.LastCheckUtc >= CheckEvery) {
                StartUpdateCheck(false);
            }

            if (busy && !_progressTimer.Enabled) _progressTimer.Start();
            else if (!busy && _progressTimer.Enabled) _progressTimer.Stop();

            RenderUpdateWindow();
        }

        /// <summary>
        /// Asks the feed for the latest release. Runs on the UI thread; the request on a worker.
        /// "manual" is the window's Check now: it reports what it finds and never starts an
        /// install, even with automatic updates on.
        /// </summary>
        void StartUpdateCheck(bool manual) {
            lock (_updateGate) {
                if (_upd.Checking || _upd.Installing || _upd.Staged) return;
                _upd.Checking = true;
                _upd.Phase = UpdatePhase.Checking;
                _upd.CheckError = null;
            }
            _updateSettings.LastCheckUtc = DateTime.UtcNow;   // even a failed check counts: next try tomorrow
            _updateSettings.Save();
            RenderUpdateWindow();

            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                UpdateCheck result = UpdateChecker.Check(AppVersion.Display);
                bool install = false;
                lock (_updateGate) {
                    _upd.Checking = false;
                    _upd.Phase = UpdatePhase.Idle;
                    _upd.InstallError = null;
                    _upd.CheckError = result.Error;
                    _upd.Found = result.Release;
                    _upd.NewerTag = result.NewerTag;
                    _upd.NewerHtml = result.HtmlUrl;
                    string tag = result.Release != null ? result.Release.Tag : null;
                    // Automatic updates install at a scheduled check, without a word; otherwise
                    // the balloon says so once. Check now only reports what it found.
                    if (UpdatePolicy.InstallAfterCheck(_updateSettings.AutoUpdate, _updateSettings.SkippedVersion, tag, manual))
                        install = true;
                    else if (UpdatePolicy.AnnounceAfterCheck(_updateSettings.AutoUpdate, _updateSettings.SkippedVersion, tag))
                        _upd.Announce = true;
                }
                if (install) StartUpdateInstall(false);
            });
        }

        /// <summary>
        /// Downloads, verifies and stages the release on offer. Safe to call from any thread.
        /// "fromWindow" is the window's Install button: that download stops when the window closes.
        /// </summary>
        void StartUpdateInstall(bool fromWindow) {
            ReleaseInfo rel;
            lock (_updateGate) {
                if (_upd.Found == null || _upd.Installing || _upd.Staged) return;
                rel = _upd.Found;
                _upd.Installing = true;
                _upd.FromWindow = fromWindow;
                _upd.CancelRequested = false;
                _upd.InstallError = null;
                _upd.Got = 0;
                _upd.Total = 0;
                _upd.Phase = UpdatePhase.Downloading;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                string error = null;
                bool cancelled = false;
                try {
                    bool staged = UpdateInstaller.Stage(rel,
                        delegate(long got, long total) {
                            lock (_updateGate) { _upd.Got = got; _upd.Total = total; }
                        },
                        delegate {
                            bool c;
                            lock (_updateGate) { c = _upd.CancelRequested; }
                            return c;
                        },
                        delegate {
                            lock (_updateGate) { _upd.Phase = UpdatePhase.Verifying; }
                        });
                    cancelled = !staged;
                } catch (Exception ex) {
                    error = ex.Message;
                }
                lock (_updateGate) {
                    _upd.Installing = false;
                    _upd.CancelRequested = false;
                    _upd.FromWindow = false;
                    if (error != null) {
                        _upd.InstallError = error;
                        _upd.Phase = UpdatePhase.Idle;
                    } else if (cancelled) {
                        _upd.Phase = UpdatePhase.Idle;   // the offer stays, and stays installed at the next check
                    } else {
                        _upd.Staged = true;
                        _upd.Phase = UpdatePhase.Staged;
                    }
                }
            });
        }

        /// <summary>
        /// Swaps the staged exe in and exits. A failure is kept for the Updates window (no
        /// dialog out of nowhere: a silent auto-update must stay silent even when it fails).
        /// </summary>
        void SwapAndRestart() {
            try {
                UpdateInstaller.SwapAndRestart();
            } catch (Exception ex) {
                lock (_updateGate) {
                    _upd.Staged = false;
                    _upd.Phase = UpdatePhase.Idle;
                    _upd.InstallError = ex.Message;
                }
                return;
            }
            OnCloseClick(null, EventArgs.Empty);   // tray icon, hook and the single-instance mutex go with it
        }

        /// <summary>
        /// Chords.exe.old is the previous version, still held by the process that just exited:
        /// try again every tick until Windows lets it go.
        /// </summary>
        static void RemoveOldExe() {
            try {
                string old = Application.ExecutablePath + ".old";
                if (File.Exists(old)) File.Delete(old);
            } catch { }
        }

        // ------------------------------------------------------------------ the Updates window

        /// <summary>Opens the one Updates window, or brings it forward if it is already open.</summary>
        void ShowUpdateWindow() {
            if (_updateWindow != null && !_updateWindow.IsDisposed) {
                if (_updateWindow.WindowState == FormWindowState.Minimized) _updateWindow.WindowState = FormWindowState.Normal;
                _updateWindow.Activate();
                _updateWindow.BringToFront();
            } else {
                UpdateForm w = new UpdateForm(this);
                w.FormClosing += OnUpdateWindowClosing;
                w.FormClosed += delegate { _updateWindow = null; };
                _updateWindow = w;
                w.Show();
            }
            UpdateTick();   // a check that was due starts now, and the window gets its first snapshot
        }

        void OnUpdateWindowClosing(object sender, FormClosingEventArgs e) {
            lock (_updateGate) {
                // Closing the window stops a download the window started. One that auto-update
                // started goes on in the background: Cancel is the way to stop that one.
                if (_upd.Installing && _upd.FromWindow) _upd.CancelRequested = true;
            }
        }

        void RenderUpdateWindow() {
            UpdateForm w = _updateWindow;
            if (w == null || w.IsDisposed) return;
            w.Render(BuildView());
        }

        UpdateView BuildView() {
            UpdateView v = new UpdateView();
            v.CurrentVersion = AppVersion.Display;
            v.CanSelfUpdate = CanSelfUpdate;
            v.AutoUpdate = _updateSettings.AutoUpdate;
            v.SkippedVersion = _updateSettings.SkippedVersion;
            v.LastCheckUtc = _updateSettings.LastCheckUtc;
            v.WaitingForEditor = _editing;
            lock (_updateGate) {
                v.Phase = _upd.Phase;
                v.Release = _upd.Found;
                v.NewerTag = _upd.NewerTag;
                v.NewerHtml = _upd.NewerHtml;
                v.CheckError = _upd.CheckError;
                v.InstallError = _upd.InstallError;
                v.BytesGot = _upd.Got;
                v.BytesTotal = _upd.Total;
                v.CanCancel = _upd.Installing && !_upd.Staged;
            }
            double left = (CheckEvery - (DateTime.UtcNow - v.LastCheckUtc)).TotalHours;
            v.NextCheckHours = left >= 1 ? (int)Math.Round(left) : 0;
            return v;
        }

        /// <summary>The tray item says which version is on offer, unless the user skipped it.</summary>
        void UpdateMenuText() {
            ReleaseInfo offer;
            lock (_updateGate) { offer = _upd.Found; }
            bool advertise = offer != null && offer.Tag != _updateSettings.SkippedVersion;
            string text = advertise ? "Updates\u2026 (" + offer.Tag + " available)" : "Updates\u2026";
            if (_miUpdates.Text != text) _miUpdates.Text = text;
        }

        // ------------------------------------------------------------------ IUpdateUi (the window's buttons)

        public void CheckNow() {
            StartUpdateCheck(true);
        }

        public void Install() {
            StartUpdateInstall(true);
        }

        public void CancelDownload() {
            lock (_updateGate) {
                if (!_upd.Installing) return;
                _upd.CancelRequested = true;
            }
            RenderUpdateWindow();
        }

        public void Skip() {
            ReleaseInfo rel;
            lock (_updateGate) { rel = _upd.Found; }
            if (rel == null) return;
            _updateSettings.SkippedVersion = rel.Tag;
            _updateSettings.Save();
            RenderUpdateWindow();
        }

        public void Unskip() {
            _updateSettings.SkippedVersion = "";
            _updateSettings.Save();
            RenderUpdateWindow();
        }

        public void SetAutoUpdate(bool on) {
            _updateSettings.AutoUpdate = on;
            _updateSettings.Save();
            RenderUpdateWindow();
        }

        public void OpenReleasePage() {
            string url = BuildView().ReleasePageUrl;
            try { Process.Start(url); } catch (Exception ex) {
                MessageBox.Show("Could not open " + url + "\r\n\r\n" + ex.Message,
                    "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ------------------------------------------------------------------ startup and shutdown

        void OnStartupClick(object sender, EventArgs e) {
            try {
                Autostart.Set(!Autostart.IsEnabled());
            } catch (Exception ex) {
                MessageBox.Show("Could not change the startup setting.\r\n\r\n" + ex.Message,
                    "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            _miStartup.Checked = Autostart.IsEnabled();
        }

        void OnCloseClick(object sender, EventArgs e) {
            try { _reloadTimer.Stop(); _reloadTimer.Dispose(); } catch { }
            try { _progressTimer.Stop(); _progressTimer.Dispose(); } catch { }
            if (_updateWindow != null && !_updateWindow.IsDisposed) {
                try {
                    UpdateForm w = _updateWindow;
                    _updateWindow = null;
                    w.FormClosing -= OnUpdateWindowClosing;   // shutting down is not "closing the window"
                    w.Dispose();
                } catch { }
            }
            DisposeIcon();
            try { _expander.Dispose(); } catch { }
            ExitThread();
        }

        void DisposeIcon() {
            if (_iconDisposed) return;
            _iconDisposed = true;
            try {
                _icon.Visible = false;
                _icon.Dispose();
            } catch { }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                try { _reloadTimer.Stop(); _reloadTimer.Dispose(); } catch { }
                try { _progressTimer.Stop(); _progressTimer.Dispose(); } catch { }
                DisposeIcon();
                try { _expander.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
