using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Chords {
    /// <summary>How the expander delivers text to the focused window. Swapped out in tests.</summary>
    internal interface IEmitter {
        void Backspaces(int count);
        void TypeUnicode(string text);
        void PasteText(string text);
        void LeftArrows(int count);
    }

    /// <summary>The real emitter: SendInput + clipboard.</summary>
    internal sealed class Win32Emitter : IEmitter {
        public void Backspaces(int count) { Output.Backspaces(count); }
        public void TypeUnicode(string text) { Output.TypeUnicode(text); }
        public void PasteText(string text) { Output.PasteText(text); }
        public void LeftArrows(int count) { Output.LeftArrows(count); }
    }

    /// <summary>
    /// Injects the replacement text into the focused window: either as Unicode keystrokes
    /// (layout independent, instant) or via the clipboard (needed for line breaks and long text).
    /// Must be called from an STA thread (the clipboard requires it).
    /// </summary>
    internal static class Output {
        // Tags every event we inject so the keyboard hook can ignore our own input.
        public const int InjectMagic = 0x43484F52; // "CHOR"

        const int ChunkSize = 64;

        // Modifier keys that are physically held while a hotkey fires. They are released for the
        // duration of the injection so the application sees plain input, then pressed again.
        static readonly int[] AllModifiers = new int[] {
            Native.VK_LCONTROL, Native.VK_RCONTROL, Native.VK_LSHIFT, Native.VK_RSHIFT,
            Native.VK_LMENU, Native.VK_RMENU, Native.VK_LWIN, Native.VK_RWIN
        };

        // Ctrl is left alone when pasting: it is the modifier Ctrl+V needs.
        static readonly int[] PasteModifiers = new int[] {
            Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_LMENU, Native.VK_RMENU,
            Native.VK_LWIN, Native.VK_RWIN
        };

        // ------------------------------------------------------------------ keystrokes

        static Native.INPUT Key(ushort vk, ushort scan, uint flags) {
            Native.INPUT i = new Native.INPUT();
            i.type = Native.INPUT_KEYBOARD;
            i.U.ki.wVk = vk;
            i.U.ki.wScan = scan;
            i.U.ki.dwFlags = flags;
            i.U.ki.time = 0;
            i.U.ki.dwExtraInfo = (IntPtr)InjectMagic;
            return i;
        }

        static bool IsExtended(int vk) {
            return vk == Native.VK_RCONTROL || vk == Native.VK_RMENU ||
                   vk == Native.VK_LWIN || vk == Native.VK_RWIN;
        }

        /// <summary>A press or release of one modifier key (with its scan code and extended flag).</summary>
        static Native.INPUT ModifierEvent(int vk, bool down) {
            ushort scan = (ushort)Native.MapVirtualKey((uint)vk, Native.MAPVK_VK_TO_VSC);
            uint flags = down ? 0u : Native.KEYEVENTF_KEYUP;
            if (IsExtended(vk)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
            return Key((ushort)vk, scan, flags);
        }

        static bool IsDown(int vk) {
            return (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        static List<int> HeldModifiers(int[] candidates) {
            List<int> held = new List<int>(candidates.Length);
            for (int i = 0; i < candidates.Length; i++) {
                if (IsDown(candidates[i])) held.Add(candidates[i]);
            }
            return held;
        }

        static void Send(Native.INPUT[] inputs) {
            if (inputs == null || inputs.Length == 0) return;
            int size = Marshal.SizeOf(typeof(Native.INPUT));
            int offset = 0;
            while (offset < inputs.Length) {
                int n = inputs.Length - offset;
                if (n > ChunkSize) n = ChunkSize;
                Native.INPUT[] chunk;
                if (offset == 0 && n == inputs.Length) {
                    chunk = inputs;
                } else {
                    chunk = new Native.INPUT[n];
                    Array.Copy(inputs, offset, chunk, 0, n);
                }
                Native.SendInput((uint)n, chunk, size);
                offset += n;
            }
        }

        public static void Backspaces(int count) {
            if (count <= 0) return;
            ushort scan = (ushort)Native.MapVirtualKey(Native.VK_BACK, Native.MAPVK_VK_TO_VSC);
            Native.INPUT[] arr = new Native.INPUT[count * 2];
            for (int i = 0; i < count; i++) {
                arr[i * 2] = Key(Native.VK_BACK, scan, 0);
                arr[i * 2 + 1] = Key(Native.VK_BACK, scan, Native.KEYEVENTF_KEYUP);
            }
            Send(arr);
        }

        /// <summary>
        /// Types text as Unicode keystrokes (surrogate pairs are sent as two consecutive code units).
        /// Any modifier the user is still holding is released first and pressed again afterwards, in the
        /// same SendInput batch, so the application sees plain characters instead of Ctrl+char.
        /// </summary>
        public static void TypeUnicode(string text) {
            if (string.IsNullOrEmpty(text)) return;

            List<int> masked = HeldModifiers(AllModifiers);
            List<Native.INPUT> inputs = new List<Native.INPUT>(text.Length * 2 + masked.Count * 2 + 2);
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], false));
            for (int i = 0; i < text.Length; i++) {
                ushort unit = (ushort)text[i];
                inputs.Add(Key(0, unit, Native.KEYEVENTF_UNICODE));
                inputs.Add(Key(0, unit, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP));
            }
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], true));

            Send(inputs.ToArray());
        }

        public static void LeftArrows(int count) {
            if (count <= 0) return;
            ushort scan = (ushort)Native.MapVirtualKey(Native.VK_LEFT, Native.MAPVK_VK_TO_VSC);

            List<int> masked = HeldModifiers(AllModifiers);
            List<Native.INPUT> inputs = new List<Native.INPUT>(count * 2 + masked.Count * 2 + 2);
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], false));
            for (int i = 0; i < count; i++) {
                inputs.Add(Key(Native.VK_LEFT, scan, Native.KEYEVENTF_EXTENDEDKEY));
                inputs.Add(Key(Native.VK_LEFT, scan, Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP));
            }
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], true));

            Send(inputs.ToArray());
        }

        // ------------------------------------------------------------------ clipboard

        static bool SetClipboardText(string text, int attempts) {
            DataObject d = new DataObject();
            d.SetData(DataFormats.UnicodeText, text ?? "");
            for (int i = 0; i < attempts; i++) {
                try {
                    Clipboard.SetDataObject(d, true);
                    return true;
                } catch (ExternalException) {
                    Thread.Sleep(25);
                } catch (Exception) {
                    return false;
                }
            }
            return false;
        }

        /// <summary>Copies every format currently on the clipboard into a private DataObject.</summary>
        static DataObject SnapshotClipboard() {
            IDataObject src = Clipboard.GetDataObject();
            if (src == null) return null;
            string[] formats = src.GetFormats(false);
            if (formats == null || formats.Length == 0) return null;
            DataObject copy = new DataObject();
            bool any = false;
            for (int i = 0; i < formats.Length; i++) {
                try {
                    object v = src.GetData(formats[i], false);
                    if (v != null) {
                        copy.SetData(formats[i], false, v);
                        any = true;
                    }
                } catch { }
            }
            return any ? copy : null;
        }

        /// <summary>
        /// Puts text on the clipboard, sends Ctrl+V, then restores the previous clipboard content.
        /// Shift/Alt/Win held by the user are released around the paste so the application sees a
        /// plain Ctrl+V, not Ctrl+Shift+V or Ctrl+Alt+V (which mean something else in most editors).
        /// </summary>
        public static void PasteText(string text) {
            DataObject snapshot = null;
            try { snapshot = SnapshotClipboard(); } catch { }

            if (!SetClipboardText(text, 15)) return;   // clipboard is locked: give up rather than type garbage

            Thread.Sleep(15);

            List<int> masked = HeldModifiers(PasteModifiers);
            bool ctrlHeld = IsDown(Native.VK_LCONTROL) || IsDown(Native.VK_RCONTROL);
            ushort scanC = (ushort)Native.MapVirtualKey(Native.VK_CONTROL, Native.MAPVK_VK_TO_VSC);
            ushort scanV = (ushort)Native.MapVirtualKey(Native.VK_V, Native.MAPVK_VK_TO_VSC);

            List<Native.INPUT> inputs = new List<Native.INPUT>(masked.Count * 2 + 6);
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], false));
            if (!ctrlHeld) inputs.Add(Key(Native.VK_CONTROL, scanC, 0));
            inputs.Add(Key(Native.VK_V, scanV, 0));
            inputs.Add(Key(Native.VK_V, scanV, Native.KEYEVENTF_KEYUP));
            if (!ctrlHeld) inputs.Add(Key(Native.VK_CONTROL, scanC, Native.KEYEVENTF_KEYUP));
            for (int i = 0; i < masked.Count; i++) inputs.Add(ModifierEvent(masked[i], true));

            Send(inputs.ToArray());
            Thread.Sleep(200);

            try {
                if (snapshot != null) Clipboard.SetDataObject(snapshot, true);
                else Clipboard.Clear();
            } catch { }
        }
    }
}
