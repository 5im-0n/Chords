using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Chords {
    /// <summary>
    /// The Updates window: whether Chords is current, the release on offer (Install / Skip),
    /// the download in flight with Cancel, and the "install new versions automatically"
    /// preference. Modeless and single-instance (TrayApp owns the one instance, the tray menu
    /// and the update balloon open it). It holds no state of its own: TrayApp feeds it an
    /// UpdateView after every change and hears the clicks through IUpdateUi.
    /// </summary>
    internal sealed class UpdateForm : Form {
        const int ClientWidth = 560;
        const int MinClientWidth = 480;
        const int HeightWithoutNotes = 230;   // version, status, detail, progress row, buttons, checkbox
        const int NotesExtra = 152;           // what the release notes box adds to the height
        const int ButtonHeight = 28;
        const int ButtonGap = 6;
        const int Edge = 12;

        readonly IUpdateUi _ui;
        readonly Font _versionFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);

        Label _version;
        Label _status;
        Label _detail;
        Label _notesLabel;
        TextBox _notes;
        ProgressBar _progress;
        Label _progressLabel;
        Button _install;
        Button _skip;
        Button _cancel;
        Button _releasePage;
        Button _checkNow;
        Button _close;
        CheckBox _auto;

        UpdateView _view;
        bool _withNotes;
        // Which buttons the current snapshot shows: the layout runs on these, not on Visible,
        // because Visible is false for every control while the window is still hidden.
        bool _showInstall, _showSkip, _showCancel, _showRelease;

        public UpdateForm(IUpdateUi ui) {
            _ui = ui;

            Text = "Chords \u2014 Updates";
            Font = new Font("Segoe UI", 9F);
            Icon = AppIcon.Get();
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;      // a window opened from the tray still gets a taskbar button

            ClientSize = new Size(ClientWidth, HeightWithoutNotes);
            Size chrome = new Size(Width - ClientSize.Width, Height - ClientSize.Height);
            MinimumSize = new Size(MinClientWidth + chrome.Width, HeightWithoutNotes + chrome.Height);

            _version = new Label();
            _version.Font = _versionFont;
            _version.AutoEllipsis = true;
            _version.TextAlign = ContentAlignment.TopLeft;

            _status = new Label();
            _status.TextAlign = ContentAlignment.TopLeft;

            _detail = new Label();
            _detail.ForeColor = SystemColors.GrayText;
            _detail.TextAlign = ContentAlignment.TopLeft;
            _detail.AutoEllipsis = true;

            _notesLabel = new Label();
            _notesLabel.TextAlign = ContentAlignment.TopLeft;

            _notes = new TextBox();
            _notes.Multiline = true;
            _notes.ReadOnly = true;
            _notes.WordWrap = true;
            _notes.ScrollBars = ScrollBars.Vertical;
            _notes.BackColor = SystemColors.Window;   // a read-only box would otherwise be grey
            _notes.TabStop = false;

            _progress = new ProgressBar();
            _progress.Minimum = 0;
            _progress.Maximum = 1000;
            _progress.Style = ProgressBarStyle.Continuous;

            _progressLabel = new Label();
            _progressLabel.TextAlign = ContentAlignment.TopLeft;
            _progressLabel.AutoEllipsis = true;

            _install = NewButton("Install", OnInstallClick);
            _skip = NewButton("Skip this version", OnSkipClick);
            _cancel = NewButton("Cancel", OnCancelClick);
            _releasePage = NewButton("Open release page", OnReleasePageClick);
            _checkNow = NewButton("Check now", OnCheckNowClick);
            _close = NewButton("Close", OnCloseClick);

            _auto = new CheckBox();
            _auto.Text = "Install new versions automatically";
            _auto.AutoSize = true;
            _auto.Click += OnAutoClick;

            Controls.AddRange(new Control[] {
                _version, _status, _detail, _notesLabel, _notes, _progress, _progressLabel,
                _install, _skip, _cancel, _releasePage, _checkNow, _close, _auto
            });

            CancelButton = _close;   // Esc closes; Enter is left alone (the window is not a dialog)

            PlaceAll();
        }

        Button NewButton(string text, EventHandler onClick) {
            Button b = new Button();
            b.Text = text;
            b.Click += onClick;
            return b;
        }

        // ------------------------------------------------------------------ rendering

        /// <summary>Draws one snapshot. Called by TrayApp after every change of the update state.</summary>
        public void Render(UpdateView v) {
            if (v == null || IsDisposed) return;
            _view = v;

            string tag = v.Release != null ? v.Release.Tag : (v.NewerTag != null ? v.NewerTag : "");
            string status;
            string detail = "";
            bool showInstall = false, showSkip = false, showCancel = false, showCheck = false, showRelease = false;
            bool checkEnabled = true, showProgress = false;
            string installText = "Install", skipText = "Skip this version";

            if (!v.CanSelfUpdate) {
                status = "This build cannot update itself, so updates are off.";
            } else if (v.Phase == UpdatePhase.Checking) {
                status = "Checking for updates\u2026";
                showCheck = true; checkEnabled = false;
            } else if (v.Phase == UpdatePhase.Downloading) {
                status = "Downloading Chords " + tag + "\u2026";
                showCancel = v.CanCancel; showProgress = true;
            } else if (v.Phase == UpdatePhase.Verifying) {
                status = "Verifying Chords " + tag + "\u2026";
                showCancel = v.CanCancel; showProgress = true;
            } else if (v.Phase == UpdatePhase.Staged) {
                status = v.WaitingForEditor
                    ? "Chords " + tag + " will be installed when you close the editor."
                    : "Installing Chords " + tag + "\u2026";
            } else if (v.Phase == UpdatePhase.Restarting) {
                status = "Restarting Chords\u2026";
            } else if (v.InstallError != null) {
                status = "Couldn't install " + (tag.Length > 0 ? "Chords " + tag : "the update") + ": " + v.InstallError;
                showInstall = true; installText = "Try again"; showRelease = true; showCheck = true;
            } else if (v.CheckError != null) {
                status = "Couldn't check for updates: " + v.CheckError;
                showCheck = true;
            } else if (v.Release != null && v.Skipped) {
                status = "Chords " + tag + " is available, but you skipped this version.";
                showInstall = true; installText = "Install anyway";
                showSkip = true; skipText = "Stop skipping"; showCheck = true;
            } else if (v.Release != null) {
                status = "Chords " + tag + " is available.";
                showInstall = true; showSkip = true; showCheck = true;
            } else if (v.NewerTag != null) {
                status = "Chords " + v.NewerTag + " is out, but it has no installer to download.";
                showRelease = true; showCheck = true;
            } else if (v.LastCheckUtc == DateTime.MinValue) {
                status = "Not checked yet.";
                showCheck = true;
            } else {
                status = "Chords " + v.CurrentVersion + " is up to date.";
                showCheck = true;
            }

            if (v.CanSelfUpdate && v.LastCheckUtc != DateTime.MinValue) {
                detail = "Last checked " + v.LastCheckUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                if (v.NextCheckHours >= 1) detail += " \u00b7 next check in about " + v.NextCheckHours + " h";
                else detail += " \u00b7 a check is due";
                if (v.AutoUpdate && v.Phase == UpdatePhase.Idle && v.Release != null && !v.Skipped &&
                    v.InstallError == null && v.CheckError == null)
                    detail += "\r\n" + tag + " will be installed automatically at the next check.";
            }

            // Release notes: only when the release has some (Chords releases often do not).
            string notes = "";
            if (v.Release != null && v.Release.Notes != null) notes = v.Release.Notes.Trim();
            SetNotes(tag, notes);

            SetText(_version, "Chords " + v.CurrentVersion);
            SetText(_status, status);
            SetText(_detail, detail);
            SetText(_install, installText);
            SetText(_skip, skipText);

            _showInstall = showInstall; _showSkip = showSkip; _showCancel = showCancel; _showRelease = showRelease;
            SetShown(_install, showInstall);
            SetShown(_skip, showSkip);
            SetShown(_cancel, showCancel);
            SetShown(_releasePage, showRelease);
            SetShown(_checkNow, showCheck);
            _checkNow.Enabled = checkEnabled;

            // The progress row is always there (the layout keeps its strip); it only fills in
            // while bytes are moving.
            SetShown(_progress, showProgress);
            SetShown(_progressLabel, showProgress);
            if (showProgress) {
                if (v.Phase == UpdatePhase.Verifying) {
                    if (_progress.Value != _progress.Maximum) _progress.Value = _progress.Maximum;
                    SetText(_progressLabel, "Verifying\u2026");
                } else {
                    double frac = v.BytesTotal > 0 ? (double)v.BytesGot / v.BytesTotal : 0;
                    if (frac < 0) frac = 0;
                    if (frac > 1) frac = 1;
                    int val = (int)Math.Round(frac * _progress.Maximum);
                    if (_progress.Value != val) _progress.Value = val;
                    SetText(_progressLabel, FormatBytes(v.BytesGot, v.BytesTotal));
                }
            }

            _auto.Checked = v.AutoUpdate;
            _auto.Enabled = v.Phase == UpdatePhase.Idle || v.Phase == UpdatePhase.Checking;
            SetShown(_auto, v.CanSelfUpdate);

            PlaceAll();
        }

        static string FormatBytes(long got, long total) {
            string size = (got / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);
            if (total <= 0) return size + " MB";
            return size + " / " + Megabytes(total);
        }

        static string Megabytes(long bytes) {
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        static void SetText(Control c, string s) {
            if (c.Text != s) c.Text = s;
        }

        /// <summary>Shows or hides a control; unrelated to the form's own visibility, unlike Visible.</summary>
        static void SetShown(Control c, bool on) {
            if (c.Visible != on) c.Visible = on;
        }

        // ------------------------------------------------------------------ layout

        void SetNotes(string tag, string notes) {
            bool on = notes.Length > 0;
            if (_withNotes != on) {
                _withNotes = on;
                int delta = on ? S(NotesExtra) : -S(NotesExtra);
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + delta);
                MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height + delta);
            }
            if (on) {
                SetText(_notesLabel, "What's new in " + tag);
                SetText(_notes, notes);
            }
            SetShown(_notesLabel, on);
            SetShown(_notes, on);
        }

        /// <summary>
        /// Scales a design pixel by the form's own auto-scale factor: the layout is recomputed
        /// on every resize, so it has to apply the DPI scale itself (WinForms scaled the
        /// controls once, before the first resize, and would otherwise scale nothing again).
        /// </summary>
        int S(int px) {
            float f = AutoScaleFactor.Height;
            if (f <= 0) f = 1;
            return (int)Math.Round(px * f);
        }

        /// <summary>Puts every control where it belongs for the current window size and notes mode.</summary>
        void PlaceAll() {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int edge = S(Edge);
            int buttonHeight = S(ButtonHeight);
            int gap = S(ButtonGap);

            _version.SetBounds(edge, S(12), w - 2 * edge, S(22));
            _status.SetBounds(edge, S(36), w - 2 * edge, S(40));
            _detail.SetBounds(edge, S(78), w - 2 * edge, S(36));

            // The button row is the bottom edge of the window (Close sits in it, at the corner);
            // the checkbox row is above it, the progress strip above that. Nothing is pinned
            // under the buttons, so hiding the checkbox never leaves a dead band under Close.
            int buttonsTop = h - edge - buttonHeight;
            int autoTop = buttonsTop - S(8) - S(22);
            int progressTop = autoTop - S(14) - S(18);

            if (_withNotes) {
                _notesLabel.SetBounds(edge, S(120), w - 2 * edge, S(18));
                _notes.SetBounds(edge, S(142), w - 2 * edge, Math.Max(0, progressTop - S(12) - S(142)));
            }
            _progress.SetBounds(edge, progressTop, S(300), S(18));
            _progressLabel.SetBounds(edge + S(308), progressTop + S(1), w - edge - (edge + S(308)), S(18));

            int x = edge;
            Button[] left = new Button[] { _install, _skip, _cancel, _releasePage };
            bool[] on = new bool[] { _showInstall, _showSkip, _showCancel, _showRelease };
            for (int i = 0; i < left.Length; i++) {
                if (!on[i]) continue;
                int bw = ButtonWidth(left[i]);
                left[i].SetBounds(x, buttonsTop, bw, buttonHeight);
                x += bw + gap;
            }

            int closeW = ButtonWidth(_close);
            _close.SetBounds(w - edge - closeW, buttonsTop, closeW, buttonHeight);
            int checkW = ButtonWidth(_checkNow);
            _checkNow.SetBounds(w - edge - closeW - gap - checkW, buttonsTop, checkW, buttonHeight);

            _auto.Location = new Point(edge, autoTop);
        }

        int ButtonWidth(Button b) {
            return Math.Max(S(88), TextRenderer.MeasureText(b.Text, b.Font).Width + S(24));
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (_version != null) PlaceAll();
        }

        // ------------------------------------------------------------------ clicks

        void OnInstallClick(object sender, EventArgs e) {
            if (_view != null && _ui != null) _ui.Install();
        }

        void OnSkipClick(object sender, EventArgs e) {
            if (_view == null || _ui == null) return;
            if (_view.Skipped) _ui.Unskip();
            else _ui.Skip();
        }

        void OnCancelClick(object sender, EventArgs e) {
            if (_ui != null) _ui.CancelDownload();
        }

        void OnReleasePageClick(object sender, EventArgs e) {
            if (_ui != null) _ui.OpenReleasePage();
        }

        void OnCheckNowClick(object sender, EventArgs e) {
            if (_ui != null) _ui.CheckNow();
        }

        void OnCloseClick(object sender, EventArgs e) {
            Close();
        }

        void OnAutoClick(object sender, EventArgs e) {
            if (_ui != null) _ui.SetAutoUpdate(_auto.Checked);
        }
    }
}
