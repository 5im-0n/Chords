// Verification harness for the output path (SendInput + clipboard). Built and run by e2e.bat.
// It opens its own window, makes sure that window really has the foreground, then asks
// Chords' Output class to type into it and reads the text box back.
// If the window cannot take the foreground nothing is sent and the run is skipped.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Chords {
    internal static class InjectCheck {
        static int _failures;

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        // A synthetic Alt tap satisfies the "received the last input" rule that otherwise
        // blocks SetForegroundWindow from a background process.
        static void UnlockForeground() {
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
        }

        static void Check(bool cond, string name) {
            Console.WriteLine((cond ? "ok   " : "FAIL ") + name);
            if (!cond) _failures++;
        }

        static void Pump(int ms) {
            int end = Environment.TickCount + ms;
            while (Environment.TickCount < end) {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        [STAThread]
        static int Main() {
            Application.EnableVisualStyles();

            Form f = new Form();
            f.Text = "Chords inject check";
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(80, 80);
            f.Size = new Size(420, 220);
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.Dock = DockStyle.Fill;
            f.Controls.Add(tb);
            f.Show();
            f.Activate();
            tb.Focus();
            Pump(150);

            // The foreground lock may refuse the first attempt; keep trying for a moment.
            for (int i = 0; i < 40 && Native.GetForegroundWindow() != f.Handle; i++) {
                UnlockForeground();
                ShowWindow(f.Handle, 5 /* SW_SHOW */);
                BringWindowToTop(f.Handle);
                SetForegroundWindow(f.Handle);
                f.Activate();
                tb.Focus();
                Application.DoEvents();
                Thread.Sleep(25);
            }
            Pump(150);

            bool focused = Native.GetForegroundWindow() == f.Handle;
            if (!focused) {
                Console.WriteLine("SKIPPED: the test window could not take the foreground; nothing was sent.");
                f.Close();
                return 2;
            }

            // 1) Unicode keystrokes
            Output.TypeUnicode("hi \u00e8");
            Pump(300);
            string got = tb.Text;
            Check(got == "hi \u00e8", "TypeUnicode typed 'hi e-grave' (got \"" + got + "\")");

            // 2) Backspaces
            tb.SelectionStart = tb.Text.Length;
            Output.Backspaces(2);
            Pump(300);
            got = tb.Text;
            Check(got == "hi", "Backspaces removed 2 characters (got \"" + got + "\")");

            // 3) Left arrows (used by {cursor})
            tb.SelectionStart = tb.Text.Length;
            tb.Text = "abcd";
            tb.SelectionStart = 4;
            Pump(100);
            Output.LeftArrows(2);
            Pump(200);
            Check(tb.SelectionStart == 2, "LeftArrows(2) moved the caret to 2 (at " + tb.SelectionStart + ")");

            // 4) Clipboard paste + restore
            tb.Text = "";
            tb.SelectionStart = 0;
            string marker = "clip-" + Guid.NewGuid().ToString("N");
            try { Clipboard.SetDataObject(marker, true); } catch { }
            Pump(50);
            // PasteText sleeps between setting the clipboard and restoring it; a real foreground
            // application keeps pumping its message loop meanwhile, so do the same here.
            Thread paster = new Thread(delegate() { Output.PasteText("Saluti,\r\nSimon"); });
            paster.SetApartmentState(ApartmentState.STA);
            paster.Start();
            Pump(1500);
            paster.Join();
            got = tb.Text;
            Check(got == "Saluti,\r\nSimon", "PasteText pasted the multiline text (got " + Escape(got) + ")");
            string after = "";
            try { after = Clipboard.GetText(); } catch { }
            Check(after == marker, "Clipboard restored after paste (got \"" + after + "\")");

            // 5) Astral plane (emoji) as two UTF-16 code units
            tb.Text = "";
            tb.SelectionStart = 0;
            Pump(100);
            Output.TypeUnicode("\U0001F44D");
            Pump(300);
            got = tb.Text;
            Console.WriteLine((got == "\U0001F44D" ? "ok   " : "note ") + "TypeUnicode surrogate pair via keystrokes (got " + Escape(got) + ")");

            f.Close();

            // 6) editor and help windows construct and use the shared app icon
            try {
                using (EditorForm ed = new EditorForm(Config.Default())) {
                    Check(ReferenceEquals(ed.Icon, AppIcon.Get()), "editor window uses the shared app icon");
                    Check(LayoutOk(ed), "editor controls fit inside the window and do not overlap");
                }
                using (HelpForm h = new HelpForm()) {
                    Check(ReferenceEquals(h.Icon, AppIcon.Get()), "help window uses the shared app icon");
                }
            } catch (Exception ex) {
                Check(false, "editor/help windows construct: " + ex.Message);
            }

            // 6b) the Updates window: one modeless window that draws every update state, lays
            //     out cleanly in each of them, and reports each click once
            try {
                FakeUpdateUi ui = new FakeUpdateUi();
                using (UpdateForm w = new UpdateForm(ui)) {
                    Check(ReferenceEquals(w.Icon, AppIcon.Get()), "updates window: uses the shared app icon");
                    Check(w.ShowInTaskbar, "updates window: gets a taskbar button (it is opened from the tray)");
                    w.Show();
                    Pump(150);

                    // up to date
                    w.Render(BaseView());
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the up-to-date layout fits and does not overlap");
                    Check(ShowsButton(w, "Check now") && ShowsButton(w, "Close") && !ShowsButton(w, "Install"),
                        "updates window: up to date, only Check now and Close are on offer");
                    Check(ShowsText(w, "Chords v0.0.1 is up to date"), "updates window: it says which version is running");
                    Check(!ShowsText(w, "What's new"), "updates window: no release notes box when there are none");
                    ClickButton(w, "Check now");
                    Check(ui.Checks == 1, "updates window: Check now calls back once");

                    // an offer with release notes: the notes box grows the window, the buttons come out
                    w.Render(OfferView("v0.0.2", "fix: the hook survives a fast user switch\r\nnew: something else"));
                    Pump(100);
                    Check(LayoutOk(w), "updates window: an offer with release notes fits and does not overlap");
                    Check(ShowsButton(w, "Install") && ShowsButton(w, "Skip this version") && ShowsButton(w, "Check now"),
                        "updates window: an offer shows Install, Skip this version and Check now");
                    Check(ShowsText(w, "Chords v0.0.2 is available"), "updates window: the offer names the version");
                    Check(ShowsText(w, "What's new in v0.0.2"), "updates window: release notes get a heading");
                    Check(ShowsText(w, "fix: the hook survives"), "updates window: the release notes are shown");
                    w.Size = w.MinimumSize;
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the offer with notes still fits at the minimum window size");
                    w.ClientSize = new Size(560, w.ClientSize.Height);
                    Pump(50);
                    ClickButton(w, "Install");
                    Check(ui.Installs == 1, "updates window: Install calls back once");
                    ClickButton(w, "Skip this version");
                    Check(ui.Skips == 1, "updates window: Skip this version calls back once");

                    // skipped: the offer is still there, with a way back
                    UpdateView skipped = OfferView("v0.0.2", "");
                    skipped.SkippedVersion = "v0.0.2";
                    w.Render(skipped);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the skipped layout fits and does not overlap");
                    Check(ShowsButton(w, "Install anyway") && ShowsButton(w, "Stop skipping"),
                        "updates window: a skipped version offers Install anyway and Stop skipping");
                    Check(!ShowsText(w, "What's new"), "updates window: the notes box goes away for a release without notes");
                    ClickButton(w, "Stop skipping");
                    Check(ui.Unskips == 1, "updates window: Stop skipping calls back once");

                    // downloading: progress, and Cancel instead of Install
                    UpdateView down = OfferView("v0.0.2", "");
                    down.Phase = UpdatePhase.Downloading;
                    down.BytesGot = 512 * 1024;
                    down.BytesTotal = 1024 * 1024;
                    down.CanCancel = true;
                    w.Render(down);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the download layout fits and does not overlap");
                    Check(ShowsButton(w, "Cancel") && !ShowsButton(w, "Install"),
                        "updates window: a download offers Cancel and not Install");
                    Check(ShowsText(w, "Downloading Chords v0.0.2"), "updates window: a download says so");
                    Check(ShowsText(w, "0.5 / 1.0 MB"), "updates window: the download shows its progress");
                    ClickButton(w, "Cancel");
                    Check(ui.Cancels == 1, "updates window: Cancel calls back once");

                    // staged: waiting for the editor, nothing left to click
                    UpdateView staged = OfferView("v0.0.2", "");
                    staged.Phase = UpdatePhase.Staged;
                    staged.WaitingForEditor = true;
                    w.Render(staged);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the staged layout fits and does not overlap");
                    Check(ShowsText(w, "will be installed when you close the editor"),
                        "updates window: a staged install says it waits for the editor");
                    Check(!ShowsButton(w, "Cancel") && !ShowsButton(w, "Install"),
                        "updates window: a staged install has nothing to click but Close");

                    // an install that failed
                    UpdateView failed = OfferView("v0.0.2", "");
                    failed.InstallError = "the download is larger than expected.";
                    w.Render(failed);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: an install failure fits and does not overlap");
                    Check(ShowsText(w, "Couldn't install Chords v0.0.2"), "updates window: an install failure says what failed");
                    Check(ShowsButton(w, "Try again") && ShowsButton(w, "Open release page"),
                        "updates window: an install failure offers Try again and the release page");
                    ClickButton(w, "Try again");
                    Check(ui.Installs == 2, "updates window: Try again starts the install again");
                    ClickButton(w, "Open release page");
                    Check(ui.ReleasePages == 1, "updates window: Open release page calls back once");

                    // a check that failed
                    UpdateView badCheck = BaseView();
                    badCheck.CheckError = "the update server cannot be reached.";
                    w.Render(badCheck);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: a failed check fits and does not overlap");
                    Check(ShowsText(w, "Couldn't check for updates"), "updates window: a failed check says so");

                    // a check in flight: Check now is there, disabled
                    UpdateView checking = BaseView();
                    checking.Phase = UpdatePhase.Checking;
                    w.Render(checking);
                    Pump(100);
                    Button now = VisibleButton(w, "Check now");
                    Check(now != null && !now.Enabled, "updates window: while a check runs, Check now is disabled");

                    // a development build: nothing to update, nothing to tick
                    UpdateView dev = BaseView();
                    dev.CanSelfUpdate = false;
                    dev.CurrentVersion = "dev";
                    w.Render(dev);
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the development-build layout fits and does not overlap");
                    Check(!ShowsButton(w, "Check now") && !ShowsButton(w, "Install"),
                        "updates window: a development build offers nothing to update");
                    CheckBox devBox = AutoCheckBox(w);
                    Check(devBox == null || !devBox.Visible, "updates window: a development build hides the auto-update checkbox");
                    Check(CloseIsBottom(w), "updates window: Close sits at the bottom even with the checkbox hidden");

                    // the checkbox is a preference and nothing more: one click, one callback
                    w.Render(BaseView());
                    Pump(100);
                    Check(LayoutOk(w), "updates window: the layout with the auto-update checkbox fits");
                    CheckBox box = AutoCheckBox(w);
                    Check(box != null && box.Visible && !box.Checked,
                        "updates window: the auto-update checkbox is always there, unticked");
                    if (box != null) {
                        ClickCheckBox(box);
                        Check(ui.LastAuto == 1 && box.Checked, "updates window: ticking the checkbox saves the preference");
                        ClickCheckBox(box);
                        Check(ui.LastAuto == 0 && !box.Checked, "updates window: unticking it saves the preference too");
                    }

                    bool closed = false;
                    w.FormClosed += delegate { closed = true; };
                    w.Close();
                    Pump(150);
                    Check(closed, "updates window: Close closes it");
                }
            } catch (Exception ex) {
                Check(false, "updates window: " + ex.Message);
            }

            // 6c) drag to sort: hovering over a row moves the dragged row there, the editors stay on it,
            //     and Save writes the new order
            try {
                using (EditorForm ed = new EditorForm(Config.Default())) {
                    ed.Show();
                    Pump(150);
                    ListBox list = FirstListBox(ed);
                    Check(list != null && list.AllowDrop, "drag-to-sort: the chord list is a drop target");
                    if (list != null && list.Items.Count == 2) {
                        string first = Convert.ToString(list.Items[0]);
                        string second = Convert.ToString(list.Items[1]);

                        // the drag has picked up row 0 and the pointer is now over row 1
                        Point screen = list.PointToScreen(new Point(5, list.GetItemRectangle(1).Top + 2));
                        IDataObject data = new DataObject(EditorForm.DragFormat, 0);
                        System.Reflection.FieldInfo dragIndex = typeof(EditorForm).GetField("_dragIndex",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        dragIndex.SetValue(ed, 0);
                        Call(ed, "OnListDragOver", list, new DragEventArgs(data, 0, screen.X, screen.Y,
                            DragDropEffects.Move, DragDropEffects.Move));
                        Check(Convert.ToString(list.Items[0]) == second && Convert.ToString(list.Items[1]) == first,
                            "drag-to-sort: hovering over row 1 moves the dragged row there (" +
                            Convert.ToString(list.Items[0]) + ", " + Convert.ToString(list.Items[1]) + ")");
                        Check(list.SelectedIndex == 1, "drag-to-sort: the moved row stays selected");
                        TextBox seq = SequenceBox(ed);
                        Check(seq != null && seq.Text == first, "drag-to-sort: the editors stay on the dragged chord");

                        Call(ed, "OnListDragDrop", list, new DragEventArgs(data, 0, screen.X, screen.Y,
                            DragDropEffects.Move, DragDropEffects.Move));

                        ed.MoveRow(0, 5);
                        Check(Convert.ToString(list.Items[0]) == second,
                            "drag-to-sort: an out-of-range target leaves the list alone");

                        Call(ed, "OnSave", ed, EventArgs.Empty);
                        Config saved = ed.Result;
                        Check(ed.Saved && saved != null && saved.Chords.Count == 2 &&
                              saved.Chords[0].Sequence == second && saved.Chords[1].Sequence == first,
                            "drag-to-sort: Save writes the reordered chords to the config");
                    }
                }
            } catch (Exception ex) {
                Check(false, "drag-to-sort: " + ex.Message);
            }

            // 7) help is modeless: the editor stays usable, and there is only ever one help window
            try {
                EditorForm ed = new EditorForm(Config.Default());
                ed.Show();
                Pump(150);

                HelpForm h1 = ed.ShowHelp();
                Pump(150);
                Check(h1.Visible, "help window opens without blocking (modeless, Visible)");
                Check(h1.Owner == ed, "help window is owned by the editor (stays in front of it)");
                Check(ed.Enabled && ed.Visible, "editor stays enabled while help is open");
                Check(!ed.Modal, "editor is not running a modal loop");
                Check(ed.Controls.Count > 0 && ed.Controls[0].Enabled, "editor controls stay interactive while help is open");

                // content is selectable / scrollable in a modeless window too
                Check(h1.Controls.Count > 0, "help window has its content control");

                HelpForm h2 = ed.ShowHelp();
                Check(ReferenceEquals(h1, h2), "Help (or F1) again reuses the open help window instead of opening a second one");

                // closing help and asking again creates a fresh window
                h1.Close();
                Pump(150);
                Check(h1.IsDisposed, "closed help window is disposed");
                HelpForm h3 = ed.ShowHelp();
                Pump(150);
                Check(h3 != h1 && h3.Visible, "help can be reopened after closing");

                // closing the editor takes help with it
                ed.Close();
                Pump(150);
                ed.Dispose();
                Pump(100);
                Check(h3.IsDisposed || !h3.Visible, "closing the editor closes the help window");
            } catch (Exception ex) {
                Check(false, "modeless help: " + ex);
            }

            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "Injection checks passed." : _failures + " injection check(s) FAILED.");
            return _failures == 0 ? 0 : 1;
        }

        static bool LayoutOk(Form f) {
            Rectangle client = f.ClientRectangle;
            Control[] cs = new Control[f.Controls.Count];
            f.Controls.CopyTo(cs, 0);
            for (int i = 0; i < cs.Length; i++) {
                if (!cs[i].Visible) continue;   // hidden controls (the progress row, the notes box) do not count
                if (!client.Contains(cs[i].Bounds)) {
                    Console.WriteLine("  outside the client area: " + cs[i].GetType().Name + " " + cs[i].Bounds);
                    return false;
                }
                for (int j = i + 1; j < cs.Length; j++) {
                    if (!cs[j].Visible) continue;
                    if (cs[i].Bounds.IntersectsWith(cs[j].Bounds)) {
                        Console.WriteLine("  overlap: " + cs[i].GetType().Name + " " + cs[i].Bounds +
                                          " / " + cs[j].GetType().Name + " " + cs[j].Bounds);
                        return false;
                    }
                }
            }
            // A window with a Close button keeps it on the bottom edge, below every other control.
            if (!CloseIsBottom(f)) return false;
            return true;
        }

        /// <summary>The Close button is the bottom-most control and sits on the bottom edge.</summary>
        static bool CloseIsBottom(Form f) {
            Button close = VisibleButton(f, "Close");
            if (close == null) return true;
            int maxBottom = 0;
            foreach (Control c in f.Controls) {
                if (c.Visible) maxBottom = Math.Max(maxBottom, c.Bottom);
            }
            int slack = Math.Max(16, f.ClientSize.Height / 10);
            if (close.Bottom != maxBottom || close.Bottom < f.ClientSize.Height - slack) {
                Console.WriteLine("  Close is not at the bottom: Close.Bottom=" + close.Bottom +
                                  ", lowest control=" + maxBottom + ", client height=" + f.ClientSize.Height);
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ the Updates window

        /// <summary>The window's callbacks, counted: one click, one count.</summary>
        sealed class FakeUpdateUi : IUpdateUi {
            public int Checks, Installs, Cancels, Skips, Unskips, ReleasePages, LastAuto = -1;
            public void CheckNow() { Checks++; }
            public void Install() { Installs++; }
            public void CancelDownload() { Cancels++; }
            public void Skip() { Skips++; }
            public void Unskip() { Unskips++; }
            public void SetAutoUpdate(bool on) { LastAuto = on ? 1 : 0; }
            public void OpenReleasePage() { ReleasePages++; }
        }

        /// <summary>A release build with nothing on offer and a check five minutes old.</summary>
        static UpdateView BaseView() {
            UpdateView v = new UpdateView();
            v.CurrentVersion = "v0.0.1";
            v.CanSelfUpdate = true;
            v.Phase = UpdatePhase.Idle;
            v.LastCheckUtc = DateTime.UtcNow.AddMinutes(-5);
            v.NextCheckHours = 24;
            return v;
        }

        static UpdateView OfferView(string tag, string notes) {
            UpdateView v = BaseView();
            ReleaseInfo rel = new ReleaseInfo();
            rel.Tag = tag;
            rel.ExeUrl = "https://github.com/5im-0n/Chords/releases/download/" + tag + "/Chords-" + tag + ".exe";
            rel.HtmlUrl = "https://github.com/5im-0n/Chords/releases/tag/" + tag;
            rel.Notes = notes;
            v.Release = rel;
            return v;
        }

        static Button VisibleButton(Form f, string text) {
            foreach (Control c in f.Controls) {
                Button b = c as Button;
                if (b != null && b.Visible && b.Text == text) return b;
            }
            return null;
        }

        static bool ShowsButton(Form f, string text) {
            return VisibleButton(f, text) != null;
        }

        /// <summary>True when some visible control's text contains the fragment.</summary>
        static bool ShowsText(Form f, string fragment) {
            foreach (Control c in f.Controls) {
                if (c.Visible && c.Text != null && c.Text.IndexOf(fragment, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        static void ClickButton(Form f, string text) {
            Button b = VisibleButton(f, text);
            if (b == null) throw new InvalidOperationException("no visible button \"" + text + "\"");
            b.PerformClick();
        }

        static CheckBox AutoCheckBox(Form f) {
            foreach (Control c in f.Controls) {
                CheckBox cb = c as CheckBox;
                if (cb != null) return cb;
            }
            return null;
        }

        /// <summary>
        /// Clicks a checkbox: CheckBox.OnClick toggles Checked and then raises Click, so raising it
        /// is the whole click (PerformClick is not public on CheckBox).
        /// </summary>
        static void ClickCheckBox(CheckBox cb) {
            System.Reflection.MethodInfo onClick = typeof(Control).GetMethod("OnClick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            onClick.Invoke(cb, new object[] { EventArgs.Empty });
        }

        // ------------------------------------------------------------------ the editor

        static ListBox FirstListBox(Form f) {
            foreach (Control c in f.Controls) {
                ListBox l = c as ListBox;
                if (l != null) return l;
            }
            return null;
        }

        static TextBox SequenceBox(Form f) {
            foreach (Control c in f.Controls) {
                TextBox t = c as TextBox;
                if (t != null && !t.Multiline) return t;
            }
            return null;
        }

        /// <summary>Calls a private method of the editor, as its own event handlers would.</summary>
        static void Call(object target, string method, params object[] args) {
            System.Reflection.MethodInfo m = target.GetType().GetMethod(method,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException(target.GetType().Name + "." + method);
            m.Invoke(target, args);
        }

        static string Escape(string s) {
            System.Text.StringBuilder sb = new System.Text.StringBuilder("\"");
            foreach (char c in s) {
                if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20 || c > 0x7E) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
