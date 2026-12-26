// End-to-end check of the real keyboard hook.
//
// 1. Starts a Chords.exe built with /define:CHORDS_TEST (that build accepts synthetic input,
//    so this harness can "type" at it).
// 2. Opens a window with a text box, forces it to the foreground and types "dd" + Tab.
// 3. Expects the text box to contain today's date (trigger typed, then erased and replaced,
//    with Tab swallowed by the hook).
// 4. Types "sals" + Enter and expects the multiline replacement to be pasted.
// 5. Rewrites the config file from outside and checks the new chords become active without a restart.
// 6. Kills the child process.
//
// The child runs against a temporary config folder (CHORDS_CONFIG_DIR), so the real
// %APPDATA%\Chords\chords.json is never touched.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class HookE2E {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);
    [DllImport("user32.dll")] static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);
    [DllImport("user32.dll")] static extern bool UnloadKeyboardLayout(IntPtr hkl);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint idThread);

    static int _failures;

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

    static void TapVk(byte vk) {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
        Thread.Sleep(20);
    }

    static void TypeVk(string upper) {
        foreach (char c in upper) TapVk((byte)c);
    }

    /// <summary>Holds Ctrl, taps the key, releases Ctrl — a real Ctrl+key combination.</summary>
    static void PressWithCtrl(byte vk) {
        PressWithCtrlExt(vk, false);
    }

    /// <summary>Same, but marks the key as an extended key (arrow keys, Insert, Delete, Home, End, ...).</summary>
    static void PressWithCtrlExt(byte vk, bool extended) {
        uint down = extended ? 1u : 0u;   // KEYEVENTF_EXTENDEDKEY
        uint up = extended ? 3u : 2u;     // KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP
        keybd_event(0x11, 0, 0, UIntPtr.Zero);          // Ctrl down
        Thread.Sleep(40);
        keybd_event(vk, 0, down, UIntPtr.Zero);
        Thread.Sleep(20);
        keybd_event(vk, 0, up, UIntPtr.Zero);
        Thread.Sleep(40);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);          // Ctrl up
        Thread.Sleep(40);
    }

    /// <summary>
    /// Holds the given modifier keys, taps <paramref name="vk"/>, and measures the time from that
    /// key press until <paramref name="done"/> reports the text has arrived.
    /// </summary>
    static int TimeChord(byte vk, bool extended, byte[] modVks, Func<bool> done) {
        uint down = extended ? 1u : 0u;
        uint up = extended ? 3u : 2u;
        for (int i = 0; i < modVks.Length; i++) {
            keybd_event(modVks[i], 0, 0, UIntPtr.Zero);
            Thread.Sleep(25);
        }

        int t0 = Environment.TickCount;
        keybd_event(vk, 0, down, UIntPtr.Zero);
        keybd_event(vk, 0, up, UIntPtr.Zero);

        int elapsed = -1;
        while (Environment.TickCount - t0 < 4000) {
            Application.DoEvents();
            if (done()) { elapsed = Environment.TickCount - t0; break; }
            Thread.Sleep(1);
        }

        for (int i = modVks.Length - 1; i >= 0; i--) {
            keybd_event(modVks[i], 0, 2, UIntPtr.Zero);
            Thread.Sleep(20);
        }
        return elapsed;
    }

    /// <summary>
    /// Waits until this thread's keyboard layout has stopped changing and returns it. Needed because
    /// Ctrl+Shift (held down by the hotkey checks above) is also Windows' shortcut for cycling between
    /// the installed keyboard layouts, and the layout switch it triggers is applied a little after the
    /// modifiers are released — possibly after we already activated our own layout.
    /// </summary>
    static IntPtr SettleLayout(int quietMs) {
        IntPtr layout = GetKeyboardLayout(0);
        int quietSince = Environment.TickCount;
        while (Environment.TickCount - quietSince < quietMs) {
            Pump(25);
            IntPtr now = GetKeyboardLayout(0);
            if (now != layout) {
                layout = now;
                quietSince = Environment.TickCount;
            }
        }
        return layout;
    }

    /// <summary>Makes <paramref name="hkl"/> the active layout of this thread and checks that it sticks.</summary>
    static bool ActivateLayout(IntPtr hkl) {
        for (int attempt = 0; attempt < 5; attempt++) {
            ActivateKeyboardLayout(hkl, 0);
            bool stuck = true;
            for (int i = 0; i < 10; i++) {          // must stay put for ~250 ms
                Pump(25);
                if (GetKeyboardLayout(0) != hkl) { stuck = false; break; }
            }
            if (stuck) return true;
        }
        return GetKeyboardLayout(0) == hkl;
    }

    /// <summary>Writes a chords.json with the given (sequence, replacement) pairs into <paramref name="dir"/>.</summary>
    static void WriteConfig(string dir, string[][] pairs) {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\n  \"caseSensitive\": false,\n  \"chords\": [\n");
        for (int i = 0; i < pairs.Length; i++) {
            sb.Append("    { \"sequence\": \"").Append(pairs[i][0]).Append("\", \"replacement\": \"");
            sb.Append(pairs[i][1].Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n"));
            sb.Append("\" }");
            sb.Append(i == pairs.Length - 1 ? "\n" : ",\n");
        }
        sb.Append("  ]\n}\n");
        File.WriteAllText(Path.Combine(dir, "chords.json"), sb.ToString(), new UTF8Encoding(false));
    }

    [STAThread]
    static int Main(string[] args) {
        string exe = args.Length > 0 ? args[0] : "bin\\test\\Chords-test.exe";
        Application.EnableVisualStyles();

        Process child = null;
        Form f = null;
        string configDir = Path.Combine(Path.GetTempPath(), "chords-e2e-" + Guid.NewGuid().ToString("N"));
        try {
            f = new Form();
            f.Text = "Chords hook e2e";
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(80, 80);
            f.Size = new Size(460, 200);
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.AcceptsTab = true;   // a tab that is NOT swallowed shows up as a character in the box
            tb.Dock = DockStyle.Fill;
            f.Controls.Add(tb);
            f.Show();
            f.Activate();
            tb.Focus();
            Pump(150);

            for (int i = 0; i < 40 && GetForegroundWindow() != f.Handle; i++) {
                keybd_event(0x12, 0, 0, UIntPtr.Zero);
                keybd_event(0x12, 0, 2, UIntPtr.Zero);
                BringWindowToTop(f.Handle);
                SetForegroundWindow(f.Handle);
                f.Activate();
                tb.Focus();
                Application.DoEvents();
                Thread.Sleep(25);
            }
            Pump(150);

            if (GetForegroundWindow() != f.Handle) {
                Console.WriteLine("SKIPPED: the test window could not take the foreground; nothing was typed.");
                return 2;
            }

            // baseline: can the harness type into its own box at all?
            TypeVk("Q");
            Pump(200);
            Check(tb.Text == "q", "baseline: harness types into its own box (got \"" + Show(tb.Text) + "\")");
            tb.Text = "";
            Pump(100);

            // The child reads its config from a temporary folder so the real one is untouched.
            Directory.CreateDirectory(configDir);
            WriteConfig(configDir, new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "sals{enter}", "Saluti,\r\nSimon" },
                new string[] { "zz{tab}", "from-file" }
            });

            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.UseShellExecute = false;
            psi.EnvironmentVariables["CHORDS_CONFIG_DIR"] = configDir;
            child = Process.Start(psi);
            Thread.Sleep(1500);   // let Chords install its hooks and show its tray icon
            Check(child != null && !child.HasExited, "Chords started and is running");
            Check(GetForegroundWindow() == f.Handle, "foreground is still the test window after Chords started");
            tb.Focus();
            Pump(100);

            // ---- dd{tab} -> {date} ------------------------------------------------
            TypeVk("DD");
            TapVk(0x09);          // Tab: must be swallowed by the hook
            Pump(900);
            string got = tb.Text;
            string today = DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
            Check(got == today, "dd{tab} expanded to the date (got \"" + Show(got) + "\", expected \"" + Show(today) + "\")");

            // ---- sals{enter} -> Saluti,\r\nSimon ----------------------------------
            TypeVk("SALS");
            TapVk(0x0D);          // Enter: must be swallowed by the hook
            Pump(1200);
            got = tb.Text;
            string expected = today + "Saluti,\r\nSimon";
            Check(got == expected, "sals{enter} expanded to the multiline text (got \"" + Show(got) + "\")");

            // ---- an unmatched trigger must pass through unchanged -------------------
            TypeVk("XY");
            TapVk(0x09);          // unmatched Tab is NOT swallowed: the box should receive a tab char
            Pump(400);
            got = tb.Text;
            Check(got == expected + "xy\t", "unmatched keys pass through untouched (got \"" + Show(got) + "\")");

            // ---- chord loaded from the temp config file -------------------------------
            TypeVk("ZZ");
            TapVk(0x09);
            Pump(700);
            got = tb.Text;
            string afterFile = expected + "xy\tfrom-file";
            Check(got == afterFile, "chord from the config file works (got \"" + Show(got) + "\")");

            // ---- external edit is picked up without a restart --------------------------
            WriteConfig(configDir, new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "yy{tab}", "reloaded" }
            });
            Pump(2600);   // the app polls the file once a second
            TypeVk("YY");
            TapVk(0x09);
            Pump(700);
            got = tb.Text;
            string afterReload = afterFile + "reloaded";
            Check(got == afterReload, "externally edited config is reloaded live (got \"" + Show(got) + "\")");

            // the removed chord must be gone
            TypeVk("ZZ");
            TapVk(0x09);
            Pump(500);
            got = tb.Text;
            Check(got == afterReload + "zz\t", "chord removed from the file is no longer active (got \"" + Show(got) + "\")");

            // ---- a modifier sequence as a hotkey: Ctrl+H -> heart ---------------------
            string beforeHotkey = got;
            WriteConfig(configDir, new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "{ctrl}H", "\u2764" }
            });
            Pump(2600);   // reload
            PressWithCtrl(0x48);
            Pump(800);
            got = tb.Text;
            Check(got == beforeHotkey + "\u2764",
                "hotkey {ctrl}H from the config fires and inserts the heart (got \"" + Show(got) + "\")");

            // without Ctrl the same key is ordinary text again
            TypeVk("H");
            Pump(400);
            got = tb.Text;
            Check(got == beforeHotkey + "\u2764h", "plain H still types normally (got \"" + Show(got) + "\")");

            // ---- arrow keys as hotkeys: Ctrl+Down -> "down!" ---------------------------
            string beforeDown = got;
            WriteConfig(configDir, new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "{ctrl}{down}", "down!" },
                new string[] { "{ctrl}H", "\u2764" }
            });
            Pump(2600);   // reload
            PressWithCtrlExt(0x28 /* VK_DOWN */, true);
            Pump(800);
            got = tb.Text;
            Check(got == beforeDown + "down!", "Ctrl+Down (extended arrow key) fires the hotkey (got \"" + Show(got) + "\")");

            // the arrow key without Ctrl is not intercepted: it must not insert anything
            // and the text box content stays the same (caret just moves)
            string beforePlainArrow = tb.Text;
            keybd_event(0x28, 0, 1, UIntPtr.Zero);
            keybd_event(0x28, 0, 3, UIntPtr.Zero);
            Pump(400);
            Check(tb.Text == beforePlainArrow, "plain Down arrow passes through without changing text");

            // ---- the reported case: Ctrl+Shift+Up -> thumbs-up emoji, and how fast ---------
            string beforeEmoji = tb.Text;
            string withEmoji = beforeEmoji + "\U0001F44D";
            WriteConfig(configDir, new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "{ctrl}{shift}{up}", "\U0001F44D" }
            });
            Pump(2600);   // reload

            string snapshot = beforeEmoji;
            int ms = TimeChord(0x26 /* VK_UP */, true, new byte[] { 0x11 /* Ctrl */, 0x10 /* Shift */ },
                delegate { return tb.Text == snapshot + "\U0001F44D"; });
            got = tb.Text;
            Check(got == withEmoji, "Ctrl+Shift+Up inserts the thumbs-up emoji (got \"" + Show(got) + "\")");
            Check(ms >= 0 && ms < 250, "Ctrl+Shift+Up latency is " + ms + " ms (typing path, no clipboard round trip)");

            // pressing it a second time is just as immediate and does not duplicate
            snapshot = tb.Text;
            int ms2 = TimeChord(0x26, true, new byte[] { 0x11, 0x10 },
                delegate { return tb.Text == snapshot + "\U0001F44D"; });
            Check(tb.Text == withEmoji + "\U0001F44D" && ms2 >= 0 && ms2 < 250,
                "a second Ctrl+Shift+Up inserts one more emoji in " + ms2 + " ms");

            // ---- dead keys must still compose while the hook is installed ---------------
            // Switch this window's thread to US-International, where ` is a dead key for the
            // grave accent, then type ` + e. It must produce è. ToUnicodeEx inside the hook
            // runs with wFlags = 4 (no state change) so the pending dead key survives.
            //
            // Note that Ctrl+Shift (held during the hotkey checks above) is also Windows' shortcut
            // for cycling the installed layouts (US and US-International are both layouts of
            // English (United States)). Its switch can land after the modifiers are released, so
            // first let the layout go quiet and then verify US-International really sticks —
            // otherwise ` and e are typed on the plain US layout and give "`e" instead of "è".
            IntPtr usIntl = LoadKeyboardLayout("00020409", 0);
            if (usIntl == IntPtr.Zero) {
                Console.WriteLine("SKIP  dead-key composition: the US-International layout is not installed");
            } else {
                IntPtr previousLayout = SettleLayout(400);
                ActivateLayout(usIntl);
                Pump(150);
                string beforeDead = tb.Text;
                TapVk(0xC0 /* VK_OEM_3: the ` ~ key, a dead key on US-International */);
                Pump(80);
                TapVk(0x45 /* E */);
                Pump(400);
                got = tb.Text;
                Check(got == beforeDead + "\u00e8",
                    "dead key composition still works with the hook active: ` + e -> è (got \"" + Show(got) + "\")");

                // and the trigger machinery still works afterwards on this layout
                TypeVk("DD");
                TapVk(0x09);
                Pump(900);
                got = tb.Text;
                Check(got == beforeDead + "\u00e8" + DateTime.Now.ToString("d", CultureInfo.CurrentCulture),
                    "text chord still fires on the US-International layout (got \"" + Show(got) + "\")");

                ActivateKeyboardLayout(previousLayout, 0);   // put the thread's layout back
                UnloadKeyboardLayout(usIntl);                // release the layout we loaded
                Pump(150);
            }
        } catch (Exception ex) {
            Console.WriteLine("ERROR " + ex);
            _failures++;
        } finally {
            try { if (child != null && !child.HasExited) child.Kill(); } catch { }
            try { if (f != null) f.Close(); } catch { }
            try { if (Directory.Exists(configDir)) Directory.Delete(configDir, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "Hook end-to-end checks passed." : _failures + " hook check(s) FAILED.");
        return _failures == 0 ? 0 : 1;
    }

    static string Show(string s) {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        foreach (char c in s) {
            if (c == '\r') sb.Append("\\r");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\t') sb.Append("\\t");
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
