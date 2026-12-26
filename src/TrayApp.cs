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

        public TrayApp() {
            _config = Config.Load();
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
            // Which build is running, greyed out at the bottom of the menu.
            ToolStripMenuItem miVersion = new ToolStripMenuItem("Chords " + AppVersion.Display);
            miVersion.Enabled = false;
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miVersion);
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
            _icon.Visible = true;

            if (_config.LoadError != null) {
                MessageBox.Show(_config.LoadError, "Chords", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            } else if (_config.FirstRun) {
                _icon.ShowBalloonTip(4000, "Chords is running",
                    "Right-click the icon in the notification area to edit chords, enable auto-start or close it.",
                    ToolTipIcon.Info);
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
