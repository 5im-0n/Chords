using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Chords {
    /// <summary>Modal editor: list of sequences on the left, the selected chord on the right.</summary>
    internal sealed class EditorForm : Form {
        readonly List<Chord> _items = new List<Chord>();
        readonly bool _caseSensitive;

        int _current = -1;
        bool _loading;
        HelpForm _helpForm;

        ListBox _list;
        TextBox _seq;
        TextBox _rep;
        ComboBox _mode;
        Button _add;
        Button _remove;
        Button _help;
        Button _save;
        Button _cancel;
        Label _status;

        // Update bar (hidden until a newer release is known), see ShowUpdate below
        const int UpdateBarHeight = 40;
        Panel _updateBar;
        Label _updateLabel;
        Button _updateNow;
        CheckBox _updateAuto;
        CheckBox _updateIgnore;
        UpdatePrompt _updatePrompt;
        bool _updateBusy;
        Control[] _bottomRow;      // anchored Bottom: move with the window's bottom edge
        Control[] _stretching;     // anchored Top|Bottom: stretch with it

        public Config Result;
        public bool Saved;

        public EditorForm(Config config) : this(config, null) {
        }

        public EditorForm(Config config, UpdatePrompt update) {
            _caseSensitive = config != null && config.CaseSensitive;
            if (config != null && config.Chords != null) {
                for (int i = 0; i < config.Chords.Count; i++) _items.Add(config.Chords[i].Clone());
            }

            BuildUi();
            FillList();
            if (_list.Items.Count > 0) {
                _current = 0;
                _loading = true;
                _list.SelectedIndex = 0;
                _loading = false;
                LoadEditors(0);
            } else {
                LoadEditors(-1);
            }

            if (update != null) ShowUpdate(update);
        }

        // ------------------------------------------------------------------ UI

        void BuildUi() {
            Text = "Chords " + AppVersion.Display + " \u2014 chords";
            Font = new Font("Segoe UI", 9F);
            Icon = AppIcon.Get();               // same picture as the tray icon
            KeyPreview = true;
            KeyDown += OnFormKeyDown;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(780, 460);
            MinimumSize = new Size(620, 380);
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            FormBorderStyle = FormBorderStyle.Sizable;

            _list = new ListBox();
            _list.Location = new Point(12, 12);
            _list.Size = new Size(250, 372);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            _list.IntegralHeight = false;
            _list.HorizontalScrollbar = true;
            _list.SelectedIndexChanged += OnSelectionChanged;

            _add = new Button();
            _add.Text = "Add";
            _add.Location = new Point(12, 392);
            _add.Size = new Size(80, 28);
            _add.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _add.Click += OnAdd;

            _remove = new Button();
            _remove.Text = "Remove";
            _remove.Location = new Point(98, 392);
            _remove.Size = new Size(84, 28);
            _remove.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _remove.Click += OnRemove;

            _help = new Button();
            _help.Text = "Help";
            _help.Location = new Point(188, 392);
            _help.Size = new Size(74, 28);
            _help.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _help.Click += OnHelp;

            Label l1 = new Label();
            l1.Text = "Sequence";
            l1.AutoSize = true;
            l1.Location = new Point(272, 8);

            _seq = new TextBox();
            _seq.Location = new Point(272, 31);
            _seq.Size = new Size(496, 23);
            _seq.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _seq.TextChanged += OnSeqChanged;

            Label l2 = new Label();
            l2.Text = "Replacement";
            l2.AutoSize = true;
            l2.Location = new Point(272, 58);

            _rep = new TextBox();
            _rep.Location = new Point(272, 81);
            _rep.Size = new Size(496, 222);
            _rep.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _rep.Multiline = true;
            _rep.AcceptsReturn = true;
            _rep.ScrollBars = ScrollBars.Vertical;
            _rep.WordWrap = true;
            _rep.TextChanged += OnRepChanged;

            Label l3 = new Label();
            l3.Text = "Insert mode";
            l3.AutoSize = true;
            l3.Location = new Point(272, 319);
            l3.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

            _mode = new ComboBox();
            _mode.DropDownStyle = ComboBoxStyle.DropDownList;
            _mode.Location = new Point(272, 342);
            _mode.Size = new Size(190, 23);
            _mode.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _mode.Items.Add("Auto (type or paste)");
            _mode.Items.Add("Type keystrokes");
            _mode.Items.Add("Paste from clipboard");
            _mode.SelectedIndex = 0;
            _mode.SelectedIndexChanged += OnModeChanged;

            _status = new Label();
            _status.Location = new Point(12, 428);
            _status.Size = new Size(548, 20);
            _status.ForeColor = Color.Firebrick;
            _status.AutoEllipsis = true;
            _status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            _save = new Button();
            _save.Text = "Save";
            _save.Location = new Point(584, 420);
            _save.Size = new Size(88, 28);
            _save.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _save.Click += OnSave;

            _cancel = new Button();
            _cancel.Text = "Cancel";
            _cancel.Location = new Point(680, 420);
            _cancel.Size = new Size(88, 28);
            _cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _cancel.DialogResult = DialogResult.Cancel;
            _cancel.Click += OnCancelClick;

            // The update bar sits under the Save/Cancel row once the window has been grown for it
            // (SetUpdateBarVisible); its controls are created now so the form's DPI scaling covers them.
            _updateBar = new Panel();
            _updateBar.Location = new Point(12, 464);
            _updateBar.Size = new Size(756, 26);
            _updateBar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _updateBar.Visible = false;

            _updateLabel = new Label();
            _updateLabel.AutoSize = true;
            _updateLabel.Location = new Point(0, 5);

            _updateNow = new Button();
            _updateNow.Text = "Update now";
            _updateNow.Location = new Point(176, 1);
            _updateNow.Size = new Size(88, 24);
            _updateNow.Click += OnUpdateNowClick;

            _updateAuto = new CheckBox();
            _updateAuto.Text = "Update automatically";
            _updateAuto.AutoSize = true;
            _updateAuto.Location = new Point(272, 3);
            _updateAuto.Click += OnUpdateAutoClick;

            _updateIgnore = new CheckBox();
            _updateIgnore.Text = "Ignore this version";
            _updateIgnore.AutoSize = true;
            _updateIgnore.Location = new Point(430, 3);
            _updateIgnore.Click += OnUpdateIgnoreClick;

            _updateBar.Controls.AddRange(new Control[] { _updateLabel, _updateNow, _updateAuto, _updateIgnore });

            AcceptButton = _save;
            CancelButton = _cancel;

            _bottomRow = new Control[] { _add, _remove, _help, l3, _mode, _status, _save, _cancel };
            _stretching = new Control[] { _list, _rep };

            Controls.AddRange(new Control[] {
                _list, _add, _remove, _help, l1, _seq, l2, _rep, l3, _mode, _status, _save, _cancel, _updateBar
            });
        }

        void FillList() {
            _loading = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            for (int i = 0; i < _items.Count; i++) _list.Items.Add(Display(_items[i]));
            _list.EndUpdate();
            _loading = false;
        }

        static string Display(Chord c) {
            string s = c.Sequence ?? "";
            return s.Length == 0 ? "(empty)" : s;
        }

        static int ModeIndex(InsertMode m) {
            if (m == InsertMode.Type) return 1;
            if (m == InsertMode.Paste) return 2;
            return 0;
        }

        static InsertMode IndexMode(int i) {
            if (i == 1) return InsertMode.Type;
            if (i == 2) return InsertMode.Paste;
            return InsertMode.Auto;
        }

        void LoadEditors(int index) {
            _loading = true;
            if (index < 0 || index >= _items.Count) {
                _seq.Text = "";
                _rep.Text = "";
                _mode.SelectedIndex = 0;
            } else {
                Chord c = _items[index];
                _seq.Text = c.Sequence ?? "";
                _rep.Text = c.Replacement ?? "";
                _mode.SelectedIndex = ModeIndex(c.Mode);
            }
            _loading = false;
            UpdateEnabledState();
        }

        void UpdateEnabledState() {
            bool on = _current >= 0 && _current < _items.Count;
            _seq.Enabled = on;
            _rep.Enabled = on;
            _mode.Enabled = on;
            _remove.Enabled = on;
        }

        // ------------------------------------------------------------------ list events

        void OnSelectionChanged(object sender, EventArgs e) {
            if (_loading) return;
            _current = _list.SelectedIndex;
            _status.Text = "";
            LoadEditors(_current);
        }

        void OnAdd(object sender, EventArgs e) {
            Chord c = new Chord();
            c.Sequence = "";
            c.Replacement = "";
            _items.Add(c);
            _list.Items.Add(Display(c));

            _current = _items.Count - 1;
            _loading = true;
            _list.SelectedIndex = _current;
            _loading = false;
            LoadEditors(_current);
            _status.Text = "";
            _seq.Focus();
        }

        void OnRemove(object sender, EventArgs e) {
            if (_current < 0 || _current >= _items.Count) return;
            int idx = _current;
            _items.RemoveAt(idx);
            _loading = true;
            _list.Items.RemoveAt(idx);
            _loading = false;

            if (_items.Count == 0) {
                _current = -1;
                LoadEditors(-1);
                _status.Text = "";
            } else {
                int next = Math.Min(idx, _items.Count - 1);
                _current = next;
                _loading = true;
                _list.SelectedIndex = next;
                _loading = false;
                LoadEditors(next);
                _status.Text = "";
            }
        }

        // ------------------------------------------------------------------ editing

        void OnSeqChanged(object sender, EventArgs e) {
            if (_loading || _current < 0 || _current >= _items.Count) return;
            Chord c = _items[_current];
            c.Sequence = _seq.Text;
            _loading = true;
            _list.Items[_current] = Display(c);
            _loading = false;
        }

        void OnRepChanged(object sender, EventArgs e) {
            if (_loading || _current < 0 || _current >= _items.Count) return;
            _items[_current].Replacement = _rep.Text;
        }

        void OnModeChanged(object sender, EventArgs e) {
            if (_loading || _current < 0 || _current >= _items.Count) return;
            _items[_current].Mode = IndexMode(_mode.SelectedIndex);
        }

        // ------------------------------------------------------------------ update bar

        /// <summary>
        /// Shows "Chords vX.Y.Z is available" with Update now, Update automatically and Ignore this
        /// version. The window grows by one strip; everything above the bar stays exactly as it was.
        /// </summary>
        internal void ShowUpdate(UpdatePrompt prompt) {
            if (prompt == null || prompt.Release == null || IsDisposed) return;
            _updatePrompt = prompt;
            _updateBusy = false;
            _updateLabel.Text = "Chords " + prompt.Release.Tag + " is available";
            _updateAuto.Checked = prompt.AutoUpdate;
            _updateIgnore.Checked = false;
            _updateNow.Visible = true;
            _updateAuto.Visible = true;
            _updateIgnore.Visible = true;
            _updateNow.Enabled = true;
            _updateAuto.Enabled = true;
            _updateIgnore.Enabled = true;
            SetUpdateBarVisible(true);
        }

        void SetUpdateBarVisible(bool on) {
            if (_updateBar == null || _updateBar.Visible == on) return;
            int delta = ScalePx(UpdateBarHeight);
            if (on) {
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + delta);
                MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height + delta);
                // The anchors just pushed the bottom row down by delta: put it back and undo the
                // stretch, so the bar gets the new strip at the very bottom.
                for (int i = 0; i < _bottomRow.Length; i++) _bottomRow[i].Top -= delta;
                for (int i = 0; i < _stretching.Length; i++) _stretching[i].Height -= delta;
                _updateBar.Location = new Point(ScalePx(12), ClientSize.Height - ScalePx(36));
                _updateBar.Visible = true;
            } else {
                _updateBar.Visible = false;
                ClientSize = new Size(ClientSize.Width, ClientSize.Height - delta);
                MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height - delta);
                for (int i = 0; i < _bottomRow.Length; i++) _bottomRow[i].Top += delta;
                for (int i = 0; i < _stretching.Length; i++) _stretching[i].Height += delta;
            }
        }

        int ScalePx(int px) {
            return (int)Math.Round(px * AutoScaleFactor.Height);
        }

        void OnUpdateNowClick(object sender, EventArgs e) {
            BeginUpdateInstall();
        }

        void OnUpdateAutoClick(object sender, EventArgs e) {
            if (_updatePrompt == null) return;
            bool on = _updateAuto.Checked;
            if (_updatePrompt.AutoUpdateChanged != null) _updatePrompt.AutoUpdateChanged(on);
            if (on) BeginUpdateInstall();   // turning it on while an update is on offer applies it now
        }

        void OnUpdateIgnoreClick(object sender, EventArgs e) {
            if (_updatePrompt == null) return;
            if (_updatePrompt.Ignore != null) _updatePrompt.Ignore();
            _updatePrompt = null;
            SetUpdateBarVisible(false);
        }

        void BeginUpdateInstall() {
            if (_updatePrompt == null || _updateBusy) return;
            _updateBusy = true;
            // The download starts now; the swap itself waits until this window is closed.
            _updateNow.Visible = false;
            _updateAuto.Visible = false;
            _updateIgnore.Visible = false;
            _updateLabel.Text = "Chords " + _updatePrompt.Release.Tag + " will be installed when you close this window";
            if (_updatePrompt.Install != null) _updatePrompt.Install();
        }

        // ------------------------------------------------------------------ help

        void OnHelp(object sender, EventArgs e) {
            ShowHelp();
        }

        void OnFormKeyDown(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.F1) {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ShowHelp();
            }
        }

        /// <summary>
        /// Opens the help window modelessly (owned by the editor, so it stays in front of it) and
        /// returns it. Calling it again while the window is open just brings that window forward:
        /// the editor stays fully usable while help is on screen.
        /// </summary>
        internal HelpForm ShowHelp() {
            if (_helpForm == null || _helpForm.IsDisposed) {
                _helpForm = new HelpForm();
                _helpForm.FormClosed += delegate { _helpForm = null; };
                _helpForm.Show(this);
            } else {
                if (_helpForm.WindowState == FormWindowState.Minimized) _helpForm.WindowState = FormWindowState.Normal;
                _helpForm.Activate();
                _helpForm.BringToFront();
            }
            return _helpForm;
        }

        // ------------------------------------------------------------------ save / cancel

        void OnSave(object sender, EventArgs e) {
            // Validate every chord.
            for (int i = 0; i < _items.Count; i++) {
                Chord c = _items[i];
                c.Compile();
                if (c.Error != null) {
                    Fail(i, "Row " + (i + 1) + " (" + Display(c) + "): " + c.Error + ".");
                    return;
                }
            }
            // Reject duplicates that would make one of the two unreachable.
            StringComparison cmp = _caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            for (int i = 0; i < _items.Count; i++) {
                for (int j = 0; j < i; j++) {
                    Chord a = _items[i];
                    Chord b = _items[j];
                    bool same;
                    if (a.IsHotkey != b.IsHotkey) same = false;
                    else if (a.IsHotkey) same = a.KeyVk == b.KeyVk && a.HotkeyMods == b.HotkeyMods;
                    else same = a.TerminatorVk == b.TerminatorVk && string.Equals(a.TriggerChars, b.TriggerChars, cmp);
                    if (same) {
                        Fail(i, "Row " + (i + 1) + " has the same sequence as row " + (j + 1) + " (" + Display(a) + ").");
                        return;
                    }
                }
            }

            Config cfg = new Config();
            cfg.CaseSensitive = _caseSensitive;
            cfg.Chords = new List<Chord>(_items);
            cfg.Compile();
            Result = cfg;
            Saved = true;
            Close();
        }

        void OnCancelClick(object sender, EventArgs e) {
            Saved = false;
            Close();
        }

        void Fail(int index, string message) {
            _status.Text = message;
            if (index >= 0 && index < _items.Count) {
                _current = index;
                _loading = true;
                _list.SelectedIndex = index;
                _loading = false;
                LoadEditors(index);
            }
            MessageBox.Show(this, message, "Chords", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void Dispose(bool disposing) {
            if (disposing && _helpForm != null) {
                try {
                    HelpForm h = _helpForm;
                    _helpForm = null;
                    if (!h.IsDisposed) h.Dispose();
                } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
