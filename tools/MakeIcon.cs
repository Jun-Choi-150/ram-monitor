// MakeIcon.cs — app.ico 생성 도구 (보라색 둥근 사각형 + 흰색 메모리 모듈, 작업 관리자 메모리 그래프 색)
// 사용: MakeIcon.exe <out.ico> [preview.png]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

static class MakeIcon
{
    static int Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("usage: MakeIcon <out.ico> [preview.png]"); return 1; }
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap bmp = Render(s))
                images.Add(s >= 256 ? Png(bmp) : Dib(bmp));
        }
        using (FileStream fs = File.Create(args[0]))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] img in images) w.Write(img);
        }
        if (args.Length > 1)
        {
            using (Bitmap bmp = Render(256)) bmp.Save(args[1], ImageFormat.Png);
        }
        return 0;
    }

    static Bitmap Render(int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float m = s * 0.03f;
            var bg = new RectangleF(m, m, s - 2 * m, s - 2 * m);
            using (GraphicsPath p = Round(bg, s * 0.22f))
            using (var br = new LinearGradientBrush(bg, Color.FromArgb(168, 85, 247), Color.FromArgb(109, 40, 217), LinearGradientMode.Vertical))
                g.FillPath(br, p);

            // 메모리 모듈 본체
            float bx = s * 0.16f, bw = s * 0.68f, by = s * 0.28f, bh = s * 0.30f;
            using (GraphicsPath p = Round(new RectangleF(bx, by, bw, bh), Math.Max(1f, s * 0.05f)))
                g.FillPath(Brushes.White, p);
            // 칩 3개
            using (var cb = new SolidBrush(Color.FromArgb(109, 40, 217)))
            {
                float cw = bw * 0.2f, ch = bh * 0.5f, gap = (bw - 3 * cw) / 4;
                for (int i = 0; i < 3; i++) g.FillRectangle(cb, bx + gap + i * (cw + gap), by + (bh - ch) / 2, cw, ch);
            }
            // 단자(핀)
            int pins = s >= 40 ? 8 : (s >= 24 ? 6 : 4);
            float pitch = bw / pins, pw = pitch * 0.55f, py = by + bh + s * 0.04f, ph = s * 0.12f;
            for (int i = 0; i < pins; i++) g.FillRectangle(Brushes.White, bx + i * pitch + (pitch - pw) / 2, py, pw, ph);
        }
        return bmp;
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        float d = rad * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static byte[] Png(Bitmap bmp)
    {
        using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    // 32bpp BMP 아이콘 항목 (BITMAPINFOHEADER + BGRA(아래→위) + AND 마스크)
    static byte[] Dib(Bitmap bmp)
    {
        int s = bmp.Width;
        BitmapData d = bmp.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[s * s * 4];
        for (int y = 0; y < s; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), px, y * s * 4, s * 4);
        bmp.UnlockBits(d);
        int maskStride = (s + 31) / 32 * 4;
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((ushort)1); w.Write((ushort)32);
            w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--) w.Write(px, y * s * 4, s * 4);
            for (int y = s - 1; y >= 0; y--)
            {
                var row = new byte[maskStride];
                for (int x = 0; x < s; x++) if (px[(y * s + x) * 4 + 3] == 0) row[x >> 3] |= (byte)(0x80 >> (x & 7));
                w.Write(row);
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
