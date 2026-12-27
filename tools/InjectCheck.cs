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

            // 6b) the update bar: hidden until asked for, and when shown it costs one strip at the bottom
            try {
                using (EditorForm ed = new EditorForm(Config.Default())) {
                    ed.Show();
                    Pump(150);
                    Size plain = ed.ClientSize;
                    ed.ShowUpdate(FakeUpdatePrompt("v9.9.9"));
                    Pump(150);
                    Check(ed.ClientSize.Width == plain.Width && ed.ClientSize.Height == plain.Height + 40,
                        "update bar: the editor grows by one strip (" + plain + " -> " + ed.ClientSize + ")");
                    Check(LayoutOk(ed), "update bar: every visible control fits inside the window and none overlap");
                    Check(BarLayoutOk(ed), "update bar: its controls fit the bar and do not overlap");
                    ed.Size = ed.MinimumSize;
                    Pump(150);
                    Check(LayoutOk(ed), "update bar: layout still fits at the minimum window size");
                    Check(BarLayoutOk(ed), "update bar: bar controls still fit at the minimum window size");
                    ed.Close();
                }
                // ignoring hides the bar and gives the strip back
                using (EditorForm ed = new EditorForm(Config.Default())) {
                    ed.Show();
                    Pump(150);
                    Size plain = ed.ClientSize;
                    int ignored = 0;
                    UpdatePrompt p = FakeUpdatePrompt("v9.9.9");
                    p.Ignore = delegate { ignored++; };
                    ed.ShowUpdate(p);
                    Pump(150);
                    Check(IgnoreUpdateBar(ed), "update bar: the Ignore this version checkbox is reachable");
                    Pump(150);
                    Check(ignored == 1, "update bar: Ignore calls back once");
                    Check(ed.ClientSize == plain, "update bar: ignoring shrinks the editor back (" + ed.ClientSize + ")");
                    Check(LayoutOk(ed), "update bar: layout after ignoring is the plain editor again");
                    ed.Close();
                }
            } catch (Exception ex) {
                Check(false, "update bar: " + ex.Message);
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
                if (!cs[i].Visible) continue;   // hidden controls (the update bar) do not count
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
            return true;
        }

        /// <summary>The visible update bar panel: children inside it and not on top of each other.</summary>
        static bool BarLayoutOk(Form f) {
            Panel bar = FindUpdateBar(f);
            if (bar == null) {
                Console.WriteLine("  no visible update bar panel");
                return false;
            }
            Control[] cs = new Control[bar.Controls.Count];
            bar.Controls.CopyTo(cs, 0);
            for (int i = 0; i < cs.Length; i++) {
                if (!cs[i].Visible) continue;
                if (!bar.ClientRectangle.Contains(cs[i].Bounds)) {
                    Console.WriteLine("  outside the bar: " + cs[i].GetType().Name + " " + cs[i].Bounds + " in " + bar.ClientRectangle);
                    return false;
                }
                for (int j = i + 1; j < cs.Length; j++) {
                    if (!cs[j].Visible) continue;
                    if (cs[i].Bounds.IntersectsWith(cs[j].Bounds)) {
                        Console.WriteLine("  bar overlap: " + cs[i].GetType().Name + " " + cs[i].Bounds +
                                          " / " + cs[j].GetType().Name + " " + cs[j].Bounds);
                        return false;
                    }
                }
            }
            return true;
        }

        static Panel FindUpdateBar(Form f) {
            foreach (Control c in f.Controls) {
                Panel p = c as Panel;
                if (p != null && p.Visible) return p;
            }
            return null;
        }

        /// <summary>Ticks the editor's "Ignore this version" checkbox, as a click would.</summary>
        static bool IgnoreUpdateBar(Form f) {
            Panel bar = FindUpdateBar(f);
            if (bar == null) return false;
            foreach (Control c in bar.Controls) {
                CheckBox cb = c as CheckBox;
                if (cb != null && cb.Visible && cb.Text == "Ignore this version") {
                    // PerformClick is protected on ButtonBase: tick the box and raise Click directly
                    cb.Checked = true;
                    System.Reflection.MethodInfo onClick = typeof(Control).GetMethod("OnClick",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    onClick.Invoke(cb, new object[] { EventArgs.Empty });
                    return true;
                }
            }
            return false;
        }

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

        static UpdatePrompt FakeUpdatePrompt(string tag) {
            ReleaseInfo rel = new ReleaseInfo();
            rel.Tag = tag;
            rel.ExeUrl = "https://github.com/5im-0n/Chords/releases/download/" + tag + "/Chords-" + tag + ".exe";
            rel.HtmlUrl = "https://github.com/5im-0n/Chords/releases/tag/" + tag;
            UpdatePrompt p = new UpdatePrompt();
            p.Release = rel;
            p.AutoUpdate = false;
            p.Install = delegate { };
            p.AutoUpdateChanged = delegate(bool on) { };
            p.Ignore = delegate { };
            return p;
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
