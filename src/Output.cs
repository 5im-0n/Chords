using System;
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
    /// (unsigned, layout independent) or via the clipboard (needed for emoji, newlines, long text).
    /// Must be called from an STA thread (the clipboard requires it).
    /// </summary>
    internal static class Output {
        // Tags every event we inject so the keyboard hook can ignore our own input.
        public const int InjectMagic = 0x43484F52; // "CHOR"

        const int ChunkSize = 64;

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

        /// <summary>Types text as Unicode keystrokes. Surrogate pairs are sent as two consecutive code units.</summary>
        public static void TypeUnicode(string text) {
            if (string.IsNullOrEmpty(text)) return;
            Native.INPUT[] arr = new Native.INPUT[text.Length * 2];
            for (int i = 0; i < text.Length; i++) {
                ushort unit = (ushort)text[i];
                arr[i * 2] = Key(0, unit, Native.KEYEVENTF_UNICODE);
                arr[i * 2 + 1] = Key(0, unit, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP);
            }
            Send(arr);
        }

        public static void LeftArrows(int count) {
            if (count <= 0) return;
            ushort scan = (ushort)Native.MapVirtualKey(Native.VK_LEFT, Native.MAPVK_VK_TO_VSC);
            Native.INPUT[] arr = new Native.INPUT[count * 2];
            for (int i = 0; i < count; i++) {
                arr[i * 2] = Key(Native.VK_LEFT, scan, Native.KEYEVENTF_EXTENDEDKEY);
                arr[i * 2 + 1] = Key(Native.VK_LEFT, scan, Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP);
            }
            Send(arr);
        }

        static void SendCtrlV() {
            ushort scanC = (ushort)Native.MapVirtualKey(Native.VK_CONTROL, Native.MAPVK_VK_TO_VSC);
            ushort scanV = (ushort)Native.MapVirtualKey(Native.VK_V, Native.MAPVK_VK_TO_VSC);
            Native.INPUT[] arr = new Native.INPUT[4];
            arr[0] = Key(Native.VK_CONTROL, scanC, 0);
            arr[1] = Key(Native.VK_V, scanV, 0);
            arr[2] = Key(Native.VK_V, scanV, Native.KEYEVENTF_KEYUP);
            arr[3] = Key(Native.VK_CONTROL, scanC, Native.KEYEVENTF_KEYUP);
            Send(arr);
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

        /// <summary>Puts text on the clipboard, sends Ctrl+V, then restores the previous clipboard content.</summary>
        public static void PasteText(string text) {
            DataObject snapshot = null;
            try { snapshot = SnapshotClipboard(); } catch { }

            if (!SetClipboardText(text, 15)) return;   // clipboard is locked: give up rather than type garbage

            Thread.Sleep(60);
            SendCtrlV();
            Thread.Sleep(300);

            try {
                if (snapshot != null) Clipboard.SetDataObject(snapshot, true);
                else Clipboard.Clear();
            } catch { }
        }
    }
}
