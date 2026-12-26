using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Chords {
    /// <summary>The tray icon and its right-click menu: edit chords, open the config file, run at startup, close.</summary>
    internal sealed class TrayApp : ApplicationContext {
        readonly NotifyIcon _icon;
        readonly Expander _expander;
        readonly ToolStripMenuItem _miStartup;
        readonly Timer _reloadTimer;
        Config _config;
        bool _iconDisposed;
        bool _editing;
        DateTime _lastWrite;
        long _lastLength;

        // Updates: a once-a-day check on a worker thread, an install on a worker thread, and the
        // swap itself on the UI thread (the 1 s timer below is the pump for all of it).
        static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);
        readonly UpdateSettings _updateSettings;
        readonly object _updateGate = new object();
        volatile bool _updateChecking;
        volatile bool _updateInstalling;
        ReleaseInfo _updateFound;     // written by the check thread, picked up by UpdateTick
        string _updateError;          // written by the install thread, ditto
        bool _updateStaged;           // the new exe is in place as Chords.exe.new
        ReleaseInfo _available;       // a newer release the user has neither installed nor ignored
        EditorForm _editor;           // the open editor, if any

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
            _miStartup = new ToolStripMenuItem("Run at startup");
            _miStartup.Click += OnStartupClick;
            ToolStripMenuItem miClose = new ToolStripMenuItem("Close");
            miClose.Click += OnCloseClick;
            menu.Items.Add(miEdit);
            menu.Items.Add(miConfig);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miStartup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miClose);
            menu.Opening += delegate { _miStartup.Checked = Autostart.IsEnabled(); };

            // Edits made in the external editor are picked up without a restart.
            _reloadTimer = new Timer();
            _reloadTimer.Interval = 1000;
            _reloadTimer.Tick += OnReloadTick;
            _reloadTimer.Start();

            _icon = new NotifyIcon();
            _icon.Icon = AppIcon.Get();
            string tip = "Chords " + AppVersion.Display + " \u2014 text expander";
            _icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;   // NotifyIcon.Text is limited to 63 chars
            _icon.ContextMenuStrip = menu;
            _icon.DoubleClick += OnEdit;
            _icon.BalloonTipClicked += OnEdit;   // "Chords vX is available" balloon opens the editor
            _icon.Visible = true;

            if (_config.LoadError != null) {
                MessageBox.Show(_config.LoadError, "Chords", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            } else if (_config.FirstRun) {
                // ToolTipIcon.None: on Windows 10/11 the balloon is a toast that shows the NotifyIcon's
                // icon (the Chords "C"); Info/Warning/Error would replace it with the generic glyph.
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
                using (EditorForm f = new EditorForm(_config, _available != null ? MakeUpdatePrompt() : null)) {
                    _editor = f;
                    f.ShowDialog();
                    _editor = null;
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
                _editor = null;
                _expander.Enabled = true;
                _editing = false;
                UpdateTick();   // an install that was waiting for the editor can go ahead now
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
        /// Runs on the UI thread once a second: picks up results from the worker threads, starts
        /// the daily check, and performs the swap once an install is staged and no editor is open.
        /// </summary>
        void UpdateTick() {
            RemoveOldExe();

            ReleaseInfo found = null;
            string failure = null;
            bool staged;
            lock (_updateGate) {
                found = _updateFound;
                _updateFound = null;
                failure = _updateError;
                _updateError = null;
                staged = _updateStaged;
            }

            if (failure != null) {
                _updateInstalling = false;
                ReportUpdateFailure(failure);
            }
            if (found != null) OnUpdateFound(found);
            if (staged && !_editing) {
                SwapAndRestart();
                return;
            }

            // one check a day; the first one right after start
            if (!_updateChecking && !_updateInstalling && _available == null &&
                DateTime.UtcNow - _updateSettings.LastCheckUtc >= CheckEvery) {
                StartUpdateCheck();
            }
        }

        void StartUpdateCheck() {
            _updateChecking = true;
            _updateSettings.LastCheckUtc = DateTime.UtcNow;   // even a failed check counts: next try tomorrow
            _updateSettings.Save();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                ReleaseInfo rel = null;
                try { rel = UpdateChecker.Check(AppVersion.Display); } catch { }
                lock (_updateGate) {
                    _updateFound = rel;
                    _updateChecking = false;
                }
            });
        }

        void OnUpdateFound(ReleaseInfo rel) {
            if (rel.Tag == _updateSettings.SkippedVersion) return;   // "Ignore this version"
            _available = rel;
            if (_updateSettings.AutoUpdate) {
                StartUpdateInstall();
                return;
            }
            if (_editing) {
                // the editor is already open: show the bar right away instead of a balloon
                if (_editor != null) _editor.ShowUpdate(MakeUpdatePrompt());
                return;
            }
            // None, not Info: the toast then shows the Chords icon rather than the standard info glyph.
            _icon.ShowBalloonTip(8000, "Chords " + rel.Tag + " is available",
                "Click here to open the editor and update.", ToolTipIcon.None);
        }

        void StartUpdateInstall() {
            if (_available == null || _updateInstalling || _updateStaged) return;
            ReleaseInfo rel = _available;
            _updateInstalling = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                string error = null;
                try { UpdateInstaller.Stage(rel, null); } catch (Exception ex) { error = ex.Message; }
                lock (_updateGate) {
                    _updateInstalling = false;
                    if (error != null) _updateError = error;
                    else _updateStaged = true;
                }
            });
        }

        UpdatePrompt MakeUpdatePrompt() {
            UpdatePrompt p = new UpdatePrompt();
            p.Release = _available;
            p.AutoUpdate = _updateSettings.AutoUpdate;
            p.Install = delegate { StartUpdateInstall(); };
            p.AutoUpdateChanged = delegate(bool on) {
                _updateSettings.AutoUpdate = on;
                _updateSettings.Save();
            };
            p.Ignore = delegate {
                if (_available == null) return;
                _updateSettings.SkippedVersion = _available.Tag;
                _updateSettings.Save();
                _available = null;
            };
            return p;
        }

        void SwapAndRestart() {
            try {
                UpdateInstaller.SwapAndRestart();
            } catch (Exception ex) {
                lock (_updateGate) { _updateStaged = false; }
                ReportUpdateFailure(ex.Message);
                return;
            }
            OnCloseClick(null, EventArgs.Empty);   // tray icon, hook and the single-instance mutex go with it
        }

        void ReportUpdateFailure(string message) {
            string tag = _available != null ? _available.Tag : "the update";
            string url = _available != null && !string.IsNullOrEmpty(_available.HtmlUrl)
                ? _available.HtmlUrl
                : "https://github.com/5im-0n/Chords/releases";
            MessageBox.Show("Chords could not install " + tag + ".\r\n\r\n" + message +
                            "\r\n\r\nYou can download it from " + url,
                "Chords", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                DisposeIcon();
                try { _expander.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
