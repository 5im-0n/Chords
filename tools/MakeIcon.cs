// Generates assets/chords.ico (multi-size PNG-in-ICO) for the Chords app.
// Build:  csc /nologo /out:tools\mkicon.exe /r:System.Drawing.dll tools\MakeIcon.cs
// Run:    tools\mkicon.exe assets\chords.ico
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

static class MakeIcon {
    static int Main(string[] args) {
        string outPath = args.Length > 0 ? args[0] : "chords.ico";
        int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        List<byte[]> pngs = new List<byte[]>();
        foreach (int s in sizes) pngs.Add(RenderPng(s));

        string dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (dir != null && dir.Length > 0 && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        using (FileStream fs = File.Create(outPath)) {
            BinaryWriter w = new BinaryWriter(fs);
            w.Write((ushort)0);                 // reserved
            w.Write((ushort)1);                 // type: icon
            w.Write((ushort)sizes.Length);      // image count
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++) {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));  // width  (0 means 256)
                w.Write((byte)(s >= 256 ? 0 : s));  // height
                w.Write((byte)0);                   // palette
                w.Write((byte)0);                   // reserved
                w.Write((ushort)1);                 // planes
                w.Write((ushort)32);                // bpp
                w.Write((uint)pngs[i].Length);
                w.Write((uint)offset);
                offset += pngs[i].Length;
            }
            for (int i = 0; i < pngs.Count; i++) w.Write(pngs[i]);
            w.Flush();
        }
        Console.WriteLine("Wrote " + outPath + " (" + sizes.Length + " sizes)");
        return 0;
    }

    static byte[] RenderPng(int size) {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb)) {
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float pad = size * 0.055f;
                RectangleF r = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
                float rad = size * 0.25f;

                using (GraphicsPath path = RoundedRect(r, rad)) {
                    using (LinearGradientBrush br = new LinearGradientBrush(
                        new PointF(0, 0), new PointF(size, size),
                        Color.FromArgb(255, 0x4F, 0x8A, 0xF7),
                        Color.FromArgb(255, 0x3B, 0x2F, 0xB7))) {
                        g.FillPath(br, path);
                    }
                }

                // white "C"
                float fontSize = size * 0.62f;
                if (fontSize < 6f) fontSize = 6f;
                using (Font f = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel)) {
                    using (StringFormat sf = new StringFormat()) {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        RectangleF textRect = new RectangleF(0, -size * 0.02f, size, size);
                        g.DrawString("C", f, Brushes.White, textRect, sf);
                    }
                }
            }
            using (MemoryStream ms = new MemoryStream()) {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static GraphicsPath RoundedRect(RectangleF r, float radius) {
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
