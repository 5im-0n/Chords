using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Chords {
    /// <summary>
    /// Owns the low-level keyboard/mouse hooks, the rolling character buffer, the trigger matcher
    /// and the worker thread that rewrites the text.
    /// The hook callbacks and all public members must be used from the thread that installed the hook
    /// (the WinForms UI thread), which is also the thread that receives the callbacks.
    /// </summary>
    internal sealed class Expander : IDisposable {
        const int BufferLimit = 256;
        const int InactivityMs = 5000;
        const uint InjectMagic = unchecked((uint)Output.InjectMagic);

        sealed class Job {
            public int Backspaces;
            public string Replacement;
            public InsertMode Mode;
        }

        // ---- config -----------------------------------------------------------------
        Chord[] _chords = new Chord[0];      // text sequences (dd{tab} ...)
        Chord[] _hotkeys = new Chord[0];     // modifier sequences ({ctrl}H ...)
        bool _caseSensitive;

        // ---- hook state (UI thread only) ---------------------------------------------
        readonly StringBuilder _buf = new StringBuilder();
        readonly List<int> _entryLengths = new List<int>();   // UTF-16 units produced by each keystroke
        readonly byte[] _keyState = new byte[256];
        readonly StringBuilder _transBuf = new StringBuilder(16);

        IntPtr _hKeyboard;
        IntPtr _hMouse;
        Native.HookProc _keyProc;
        Native.HookProc _mouseProc;
        IntPtr _lastForeground;
        int _lastTick;
        int _swallowVk;

        // ---- worker -------------------------------------------------------------------
        readonly BlockingCollection<Job> _jobs = new BlockingCollection<Job>();
        readonly Thread _worker;
        readonly IEmitter _emitter;

        /// <summary>When false the hook passes every keystroke through (used while the editor is open).</summary>
        public volatile bool Enabled = true;

        // Environment probes. They read the real keyboard / foreground window by default;
        // the headless tests replace them so results do not depend on what is physically held down.
        internal Func<int, bool> ModifierDown = delegate(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; };
        internal Func<bool> CapsLockOn = delegate { return (Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0; };
        internal Func<IntPtr> Foreground = delegate { return Native.GetForegroundWindow(); };

        public Expander(Config config) : this(config, new Win32Emitter()) { }

        internal Expander(Config config, IEmitter emitter) {
            _emitter = emitter;
            SetConfig(config);
            _lastTick = Environment.TickCount;
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.SetApartmentState(ApartmentState.STA);
            _worker.Name = "Chords worker";
            _worker.Start();
        }

        public void SetConfig(Config config) {
            _caseSensitive = config != null && config.CaseSensitive;
            List<Chord> list = new List<Chord>();
            List<Chord> hot = new List<Chord>();
            if (config != null && config.Chords != null) {
                for (int i = 0; i < config.Chords.Count; i++) {
                    Chord c = config.Chords[i];
                    if (!c.Enabled) continue;
                    if (c.Error != null) continue;
                    if (c.IsHotkey) {
                        if (c.KeyVk != 0 && c.HotkeyMods != 0) hot.Add(c);
                        continue;
                    }
                    if (c.TerminatorVk == 0) continue;
                    if (string.IsNullOrEmpty(c.TriggerChars)) continue;
                    list.Add(c);
                }
            }
            // Longest trigger first so "dddd" wins over "dd".
            list.Sort(delegate(Chord a, Chord b) { return b.TriggerChars.Length.CompareTo(a.TriggerChars.Length); });
            _chords = list.ToArray();
            _hotkeys = hot.ToArray();
        }

        public void Install() {
            _keyProc = KeyboardProc;
            _mouseProc = MouseProc;
            IntPtr hMod = Native.GetModuleHandle(null);
            _hKeyboard = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyProc, hMod, 0);
            if (_hKeyboard == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            _hMouse = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, hMod, 0);   // optional: resets the buffer on clicks
        }

        public void Dispose() {
            if (_hKeyboard != IntPtr.Zero) {
                Native.UnhookWindowsHookEx(_hKeyboard);
                _hKeyboard = IntPtr.Zero;
            }
            if (_hMouse != IntPtr.Zero) {
                Native.UnhookWindowsHookEx(_hMouse);
                _hMouse = IntPtr.Zero;
            }
            try { _jobs.CompleteAdding(); } catch { }
        }

        // ============================================================================ hooks

        IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                try {
                    int msg = wParam.ToInt32();
                    bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                    bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                    if (down || up) {
                        Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
#if CHORDS_TEST
                        // Test builds accept synthetic input so the end-to-end harness can drive the hook.
                        bool injected = false;
#else
                        bool injected = (k.flags & Native.LLKHF_INJECTED) != 0 ||
                                        unchecked((uint)k.dwExtraInfo.ToInt64()) == InjectMagic;
#endif
                        if (!injected) {
                            if (down) {
                                if (OnKeyDown((int)k.vkCode, (int)k.scanCode)) return (IntPtr)1;
                            } else {
                                if (OnKeyUp((int)k.vkCode)) return (IntPtr)1;
                            }
                        }
                    }
                } catch {
                    // never let an exception escape a hook callback
                }
            }
            return Native.CallNextHookEx(_hKeyboard, nCode, wParam, lParam);
        }

        IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                int msg = wParam.ToInt32();
                // Only button presses move the caret; mouse moves are ignored for speed.
                if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN ||
                    msg == Native.WM_MBUTTONDOWN || msg == Native.WM_XBUTTONDOWN) {
                    ResetBuffer();
                }
            }
            return Native.CallNextHookEx(_hMouse, nCode, wParam, lParam);
        }

        internal bool OnKeyUp(int vk) {
            if (_swallowVk != 0 && vk == _swallowVk) {
                _swallowVk = 0;
                return true;
            }
            return false;
        }

        /// <summary>Returns true when the keystroke must be swallowed. Called from the hook (and from tests).</summary>
        internal bool OnKeyDown(int vk, int scan) {
            if (!Enabled) {
                ResetBuffer();
                return false;
            }

            // Auto-repeat of a key we already swallowed stays swallowed and never fires twice.
            // Any other key going down means the swallowed key is no longer held.
            if (_swallowVk != 0) {
                if (vk == _swallowVk) return true;
                _swallowVk = 0;
            }

            int now = Environment.TickCount;
            if (unchecked(now - _lastTick) > InactivityMs) ResetBuffer();
            _lastTick = now;

            IntPtr fg = Foreground();
            if (fg != _lastForeground) {
                ResetBuffer();
                _lastForeground = fg;
            }

            bool shift = ModifierDown(Native.VK_SHIFT);
            bool ctrl = ModifierDown(Native.VK_CONTROL);
            bool alt = ModifierDown(Native.VK_MENU);
            bool win = ModifierDown(Native.VK_LWIN) || ModifierDown(Native.VK_RWIN);
            bool altGr = alt && ModifierDown(Native.VK_RMENU);   // AltGr arrives as Ctrl+right-Alt

            uint mods = 0;
            if (ctrl) mods |= Chord.ModCtrl;
            if (alt) mods |= Chord.ModAlt;
            if (shift) mods |= Chord.ModShift;
            if (win) mods |= Chord.ModWin;

            // CapsLock and the modifier keys themselves do not break a sequence.
            if (vk == Native.VK_CAPITAL) {
                ResetBuffer();
                return false;
            }
            if (IsModifierKey(vk)) return false;

            // Hotkeys ({ctrl}H ...): the modifiers must match exactly; the key is swallowed.
            if (mods != 0 && TryFireHotkey(vk, mods)) return true;

            // Win+anything else: system shortcut, never a text trigger.
            if (win) {
                ResetBuffer();
                return false;
            }

            // Ctrl/Alt chords (copy, paste, Alt+Tab, menu accelerators ...) are real shortcuts.
            if ((ctrl || alt) && !altGr) {
                ResetBuffer();
                return false;
            }

            // ---- terminator keys -----------------------------------------------------
            if (vk == Native.VK_TAB || vk == Native.VK_RETURN || vk == Native.VK_SPACE) {
                bool plain = !shift && !ctrl && !alt;
                if (plain && TryFire(vk)) return true;   // swallow the commit key
                if (vk == Native.VK_SPACE) {
                    AppendEntry(" ");                    // spaces are ordinary characters inside a trigger
                    return false;
                }
                ResetBuffer();
                return false;
            }

            // ---- ordinary character ----------------------------------------------------
            string ch = Translate(vk, scan, fg);
            if (string.IsNullOrEmpty(ch)) {
                ResetBuffer();
                return false;
            }
            AppendEntry(ch);
            return false;
        }

        /// <summary>Turns a virtual key into the character it produces on the foreground window's layout.</summary>
        string Translate(int vk, int scan, IntPtr foreground) {
            byte[] ks = _keyState;
            Array.Clear(ks, 0, ks.Length);
            if (ModifierDown(Native.VK_SHIFT)) ks[Native.VK_SHIFT] = 0x80;
            if (ModifierDown(Native.VK_LSHIFT)) ks[Native.VK_LSHIFT] = 0x80;
            if (ModifierDown(Native.VK_RSHIFT)) ks[Native.VK_RSHIFT] = 0x80;
            if (ModifierDown(Native.VK_CONTROL)) ks[Native.VK_CONTROL] = 0x80;
            if (ModifierDown(Native.VK_LCONTROL)) ks[Native.VK_LCONTROL] = 0x80;
            if (ModifierDown(Native.VK_RCONTROL)) ks[Native.VK_RCONTROL] = 0x80;
            if (ModifierDown(Native.VK_MENU)) ks[Native.VK_MENU] = 0x80;
            if (ModifierDown(Native.VK_LMENU)) ks[Native.VK_LMENU] = 0x80;
            if (ModifierDown(Native.VK_RMENU)) ks[Native.VK_RMENU] = 0x80;
            if (CapsLockOn()) ks[Native.VK_CAPITAL] = 0x01;

            IntPtr hkl = LayoutOf(foreground);
            _transBuf.Length = 0;
            // The no-state-change flag is essential: a plain ToUnicodeEx call in a low-level hook
            // mutates the kernel keyboard buffer, consuming any pending dead key so the focused
            // application never composes è from ` + e.
            int n = Native.ToUnicodeEx((uint)vk, (uint)scan, ks, _transBuf, 16, Native.TOUNICODE_NO_STATE_CHANGE, hkl);

            if (n < 0) {
                // Dead key (accent or diacritic): no character yet, and the application keeps the
                // pending dead key to combine with the next keystroke. Reset our buffer and pass it on.
                return null;
            }
            if (n <= 0) return "";
            return _transBuf.ToString();
        }

        static IntPtr LayoutOf(IntPtr hwnd) {
            uint pid;
            uint tid = Native.GetWindowThreadProcessId(hwnd, out pid);
            IntPtr hkl = IntPtr.Zero;
            if (tid != 0) hkl = Native.GetKeyboardLayout(tid);
            if (hkl == IntPtr.Zero) hkl = Native.GetKeyboardLayout(0);
            return hkl;
        }

        // ============================================================================ buffer + matcher

        void ResetBuffer() {
            _buf.Length = 0;
            _entryLengths.Clear();
        }

        void AppendEntry(string text) {
            if (_buf.Length + text.Length > BufferLimit) ResetBuffer();
            _buf.Append(text);
            _entryLengths.Add(text.Length);
        }

        /// <summary>If the buffer ends with a chord that commits on <paramref name="termVk"/>, enqueue it and return true.</summary>
        bool TryFire(int termVk) {
            Chord[] chords = _chords;
            for (int i = 0; i < chords.Length; i++) {
                Chord c = chords[i];
                if (c.TerminatorVk != termVk) continue;
                string chars = c.TriggerChars;
                if (!TailMatches(_buf, chars, _caseSensitive)) continue;

                int backspaces = CountEntries(chars.Length);
                ResetBuffer();
                _swallowVk = termVk;
                Queue(c, backspaces);
                return true;
            }
            return false;
        }

        /// <summary>
        /// If a hotkey chord matches this key and modifier mask exactly, enqueue it and return true.
        /// Hotkeys replace nothing, so they never send Backspaces.
        /// </summary>
        bool TryFireHotkey(int vk, uint mods) {
            Chord[] hot = _hotkeys;
            for (int i = 0; i < hot.Length; i++) {
                Chord c = hot[i];
                if (c.KeyVk != vk || c.HotkeyMods != mods) continue;
                ResetBuffer();
                _swallowVk = vk;
                Queue(c, 0);
                return true;
            }
            return false;
        }

        void Queue(Chord c, int backspaces) {
            Job job = new Job();
            job.Backspaces = backspaces;
            job.Replacement = c.Replacement;
            job.Mode = c.Mode;
            try { _jobs.Add(job); } catch { }
        }

        /// <summary>How many keystrokes produced the last <paramref name="units"/> UTF-16 units of the buffer.</summary>
        int CountEntries(int units) {
            int sum = 0;
            int count = 0;
            for (int i = _entryLengths.Count - 1; i >= 0 && sum < units; i--) {
                sum += _entryLengths[i];
                count++;
            }
            return count;
        }

        internal static bool TailMatches(StringBuilder buf, string chars, bool caseSensitive) {
            int bl = buf.Length;
            int cl = chars.Length;
            if (cl == 0 || bl < cl) return false;
            int start = bl - cl;
            for (int i = 0; i < cl; i++) {
                char a = buf[start + i];
                char b = chars[i];
                if (a == b) continue;
                if (caseSensitive) return false;
                if (char.ToLowerInvariant(a) != char.ToLowerInvariant(b)) return false;
            }
            return true;
        }

        // ============================================================================ worker

        void WorkerLoop() {
            try {
                foreach (Job job in _jobs.GetConsumingEnumerable()) {
                    try {
                        Execute(job);
                    } catch {
                        // a failed injection must never kill the worker
                    }
                }
            } catch { }
        }

        void Execute(Job job) {
            if (job.Backspaces > 0) {
                Thread.Sleep(20);                       // let the swallowed commit key settle
                _emitter.Backspaces(job.Backspaces);
                Thread.Sleep(15);
            }

            string afterCursor;
            bool hasCursor;
            string text = TextEngine.Expand(job.Replacement ?? "", out afterCursor, out hasCursor);

            bool paste = job.Mode == InsertMode.Paste ||
                         (job.Mode == InsertMode.Auto && TextEngine.NeedsPaste(text));

            if (paste) _emitter.PasteText(text);
            else _emitter.TypeUnicode(text);

            if (hasCursor && !string.IsNullOrEmpty(afterCursor)) {
                int elements = TextEngine.CountTextElements(afterCursor);
                if (elements > 0 && elements <= 200) _emitter.LeftArrows(elements);   // best effort: move the caret back
            }
        }

        // ============================================================================ helpers

        static bool IsModifierKey(int vk) {
            return vk == Native.VK_SHIFT || vk == Native.VK_LSHIFT || vk == Native.VK_RSHIFT ||
                   vk == Native.VK_CONTROL || vk == Native.VK_LCONTROL || vk == Native.VK_RCONTROL ||
                   vk == Native.VK_MENU || vk == Native.VK_LMENU || vk == Native.VK_RMENU;
        }
    }
}
