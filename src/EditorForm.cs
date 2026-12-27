using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Chords {
    /// <summary>Modal editor: list of sequences on the left, the selected chord on the right.</summary>
    internal sealed class EditorForm : Form {
        readonly List<Chord> _items = new List<Chord>();
        readonly List<Chord> _original = new List<Chord>();   // as loaded: what "unchanged" means
        readonly bool _caseSensitive;

        int _current = -1;
        bool _loading;
        HelpForm _helpForm;

        // Drag-to-sort state (see the drag handlers below)
        int _dragIndex = -1;       // row the mouse went down on, then the row being dragged
        int _dragFrom = -1;        // where that row started
        Point _dragStart;
        Point _dragPoint;          // last pointer position over the list, in list coordinates
        Chord[] _dragOrder;        // the order before the drag, put back if the drag is cancelled
        Timer _dragScroll;         // scrolls the list while the pointer rests at its top or bottom edge

        ListBox _list;
        TextBox _seq;
        TextBox _rep;
        ComboBox _mode;
        Button _add;
        Button _remove;
        Button _help;
        Button _save;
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
                for (int i = 0; i < config.Chords.Count; i++) {
                    _items.Add(config.Chords[i].Clone());
                    _original.Add(config.Chords[i].Clone());
                }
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
            _list.AllowDrop = true;                 // rows can be dragged to sort them
            _list.MouseDown += OnListMouseDown;
            _list.MouseUp += OnListMouseUp;
            _list.MouseMove += OnListMouseMove;
            _list.DragOver += OnListDragOver;
            _list.DragDrop += OnListDragDrop;

            _dragScroll = new Timer();
            _dragScroll.Interval = DragScrollMs;
            _dragScroll.Tick += OnDragScrollTick;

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
            _status.Size = new Size(656, 20);
            _status.ForeColor = Color.Firebrick;
            _status.AutoEllipsis = true;
            _status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            _save = new Button();
            _save.Text = "Save";
            _save.Location = new Point(680, 420);
            _save.Size = new Size(88, 28);
            _save.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _save.Click += OnSave;

            // The update bar sits under the Save row once the window has been grown for it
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

            _bottomRow = new Control[] { _add, _remove, _help, l3, _mode, _status, _save };
            _stretching = new Control[] { _list, _rep };

            Controls.AddRange(new Control[] {
                _list, _add, _remove, _help, l1, _seq, l2, _rep, l3, _mode, _status, _save, _updateBar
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

        // ------------------------------------------------------------------ drag to sort

        // Rows are reordered live while the mouse button is held down: the row under the pointer
        // becomes the slot of the dragged chord, so the list always shows the order that a drop
        // would save. Esc (or dropping outside the list) puts the rows back the way they were.
        internal const string DragFormat = "Chords.ChordRow";
        const int DragScrollMs = 80;

        void OnListMouseDown(object sender, MouseEventArgs e) {
            _dragIndex = -1;
            _dragOrder = null;
            if (e.Button != MouseButtons.Left || _items.Count < 2) return;
            int i = _list.IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches) return;     // a click in the empty space below the rows
            _dragIndex = i;
            _dragStart = e.Location;
        }

        void OnListMouseUp(object sender, MouseEventArgs e) {
            _dragIndex = -1;
        }

        void OnListMouseMove(object sender, MouseEventArgs e) {
            if (_dragIndex < 0 || e.Button != MouseButtons.Left) return;
            if (_dragIndex >= _items.Count) { _dragIndex = -1; return; }
            Size threshold = SystemInformation.DragSize;    // a click with a shaky hand is not a drag
            if (Math.Abs(e.X - _dragStart.X) < threshold.Width &&
                Math.Abs(e.Y - _dragStart.Y) < threshold.Height) return;

            int from = _dragIndex;
            EnsureCurrent(from);                // the editors show the chord that is being dragged
            _dragFrom = from;
            _dragOrder = _items.ToArray();
            DragDropEffects effect = _list.DoDragDrop(new DataObject(DragFormat, from), DragDropEffects.Move);
            Chord[] before = _dragOrder;
            _dragOrder = null;
            _dragIndex = -1;
            _dragScroll.Stop();
            if (effect == DragDropEffects.None) RestoreOrder(before);
        }

        void OnListDragOver(object sender, DragEventArgs e) {
            if (!DragFromList(e)) {
                e.Effect = DragDropEffects.None;
                return;
            }
            e.Effect = DragDropEffects.Move;
            Point p = _list.PointToClient(new Point(e.X, e.Y));
            _dragPoint = p;
            DragTo(p);
            // Near the top or bottom edge the list keeps scrolling a row at a time until the
            // pointer leaves the edge or the list reaches its end.
            if (ScrollStep(p) != 0) {
                if (!_dragScroll.Enabled) _dragScroll.Start();
            } else {
                _dragScroll.Stop();
            }
        }

        void OnListDragDrop(object sender, DragEventArgs e) {
            _dragScroll.Stop();
            if (!DragFromList(e)) {
                e.Effect = DragDropEffects.None;
                return;
            }
            e.Effect = DragDropEffects.Move;
            DragTo(_list.PointToClient(new Point(e.X, e.Y)));
            _dragIndex = -1;
            _dragOrder = null;
            _status.Text = "";
        }

        void OnDragScrollTick(object sender, EventArgs e) {
            if (_dragIndex < 0) { _dragScroll.Stop(); return; }
            int step = ScrollStep(_dragPoint);
            if (step == 0 || !ScrollList(step)) { _dragScroll.Stop(); return; }
            DragTo(_dragPoint);
        }

        bool DragFromList(DragEventArgs e) {
            return _dragIndex >= 0 && e.Data != null && e.Data.GetDataPresent(DragFormat);
        }

        /// <summary>Moves the dragged row to the row under the pointer (or the nearest visible one).</summary>
        void DragTo(Point p) {
            if (_dragIndex < 0 || _items.Count == 0) return;
            int to = _list.IndexFromPoint(p);
            if (to == ListBox.NoMatches) to = NearestVisibleRow(p);
            if (to != _dragIndex) MoveRow(_dragIndex, to);
        }

        /// <summary>The row to use for a pointer that is past the last visible row or above the first.</summary>
        int NearestVisibleRow(Point p) {
            int first = Math.Min(_list.TopIndex, _items.Count - 1);
            if (p.Y < _list.GetItemRectangle(first).Top) return first;
            int last = first;
            for (int i = first; i < _items.Count; i++) {
                if (_list.GetItemRectangle(i).Top >= _list.ClientSize.Height) break;
                last = i;
            }
            return last;
        }

        /// <summary>One scroll step for a pointer in the top (-1) or bottom (+1) edge band, else 0.</summary>
        int ScrollStep(Point p) {
            int band = Math.Max(16, _list.Font.Height);
            if (p.Y < band) return -1;
            if (p.Y >= _list.ClientSize.Height - band) return 1;
            return 0;
        }

        bool ScrollList(int step) {
            int top = _list.TopIndex;
            int next = top + step;
            if (next < 0) return false;
            _list.TopIndex = next;              // the setter clamps to the last page
            return _list.TopIndex != top;       // false once the list cannot scroll further
        }

        /// <summary>
        /// Moves row <paramref name="from"/> to position <paramref name="to"/> in the list and in
        /// the model. The editors keep editing the same chord, which is the row that moved.
        /// Out-of-range indices are ignored.
        /// </summary>
        internal void MoveRow(int from, int to) {
            if (from == to || from < 0 || to < 0 || from >= _items.Count || to >= _items.Count) return;
            Chord c = _items[from];
            _items.RemoveAt(from);
            _items.Insert(to, c);

            _loading = true;
            _list.Items.RemoveAt(from);
            _list.Items.Insert(to, Display(c));
            _dragIndex = to;
            _current = to;
            _list.SelectedIndex = to;
            _loading = false;
        }

        /// <summary>Selects a row the way a click would, without raising the selection event.</summary>
        void EnsureCurrent(int index) {
            if (_current == index || index < 0 || index >= _items.Count) return;
            _current = index;
            _loading = true;
            _list.SelectedIndex = index;
            _loading = false;
            LoadEditors(index);
            _status.Text = "";
        }

        /// <summary>Puts the rows back the way they were before a cancelled drag.</summary>
        void RestoreOrder(Chord[] order) {
            if (order == null || order.Length != _items.Count) return;
            _items.Clear();
            _items.AddRange(order);
            FillList();
            int index = Math.Max(0, Math.Min(_dragFrom, _items.Count - 1));
            _current = index;
            _loading = true;
            _list.SelectedIndex = index;
            _loading = false;
            LoadEditors(index);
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

        // ------------------------------------------------------------------ save / close

        void OnSave(object sender, EventArgs e) {
            if (TrySave()) Close();
        }

        /// <summary>
        /// Validates every chord and, if all of them pass, stores the result in Result and marks
        /// the editor Saved. Returns false (after telling the user what is wrong) otherwise.
        /// </summary>
        bool TrySave() {
            // Validate every chord.
            for (int i = 0; i < _items.Count; i++) {
                Chord c = _items[i];
                c.Compile();
                if (c.Error != null) {
                    Fail(i, "Row " + (i + 1) + " (" + Display(c) + "): " + c.Error + ".");
                    return false;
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
                        return false;
                    }
                }
            }

            Config cfg = new Config();
            cfg.CaseSensitive = _caseSensitive;
            cfg.Chords = new List<Chord>(_items);
            cfg.Compile();
            Result = cfg;
            Saved = true;
            return true;
        }

        /// <summary>True when the chords differ from the ones the editor was opened with.</summary>
        bool IsDirty() {
            if (_items.Count != _original.Count) return true;
            for (int i = 0; i < _items.Count; i++) {
                Chord a = _items[i];
                Chord b = _original[i];
                if (a.Sequence != b.Sequence || a.Replacement != b.Replacement || a.Mode != b.Mode) return true;
            }
            return false;
        }

        /// <summary>
        /// There is no Cancel button: closing the window is how you leave the editor. With unsaved
        /// changes it asks first — Save discards nothing, No throws the edits away, Cancel (or the
        /// X of the question box) keeps editing. A failed save keeps the editor open on the bad row.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (!Saved && e.CloseReason == CloseReason.UserClosing && IsDirty()) {
                DialogResult r = MessageBox.Show(this,
                    "Save your changes?", "Chords",
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                if (r == DialogResult.Cancel) {
                    e.Cancel = true;
                    return;
                }
                if (r == DialogResult.Yes && !TrySave()) {
                    e.Cancel = true;
                    return;
                }
            }
            base.OnFormClosing(e);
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
            if (disposing && _dragScroll != null) {
                _dragScroll.Stop();
                _dragScroll.Dispose();
                _dragScroll = null;
            }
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
