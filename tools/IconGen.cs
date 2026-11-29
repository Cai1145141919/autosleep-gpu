// ============================================================
//  dGPU AutoSleep 独显自动休眠
//  版权所有 (c) 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）
//  原始来源：https://github.com/Cai1145141919/autosleep-gpu
//  本文件受「署名许可」保护：使用/修改/再分发必须保留上述署名与来源，不得移除。
// ============================================================
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace AutosleepIcon
{
    /// <summary>生成多尺寸 32 位 ICO（DIB 条目），供 /win32icon 使用。图案：电池 + 电量条。</summary>
    internal static class Program
    {
        private static void Main(string[] args)
        {
            string outPath = args.Length > 0 ? args[0] : "app.ico";
            int[] sizes = new int[] { 16, 20, 24, 32, 48, 64, 128, 256 };

            MemoryStream dir = new MemoryStream();
            MemoryStream bodies = new MemoryStream();
            BinaryWriter dw = new BinaryWriter(dir);
            dw.Write((ushort)0);
            dw.Write((ushort)1);
            dw.Write((ushort)sizes.Length);

            foreach (int s in sizes)
            {
                byte[] dib = Render(s);
                dw.Write((byte)(s >= 256 ? 0 : s));
                dw.Write((byte)(s >= 256 ? 0 : s));
                dw.Write((byte)0);
                dw.Write((byte)0);
                dw.Write((ushort)1);
                dw.Write((ushort)32);
                dw.Write((uint)dib.Length);
                dw.Write((uint)(6 + 16 * sizes.Length + bodies.Length));
                bodies.Write(dib, 0, dib.Length);
            }

            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                dir.Position = 0; dir.CopyTo(fs);
                bodies.Position = 0; bodies.CopyTo(fs);
            }
            Console.WriteLine("OK " + outPath + " " + new FileInfo(outPath).Length + " bytes");
        }

        private static byte[] Render(int S)
        {
            using (Bitmap bmp = new Bitmap(S, S, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (GraphicsPath bg = Round(new Rectangle(0, 0, S - 1, S - 1), S * 0.22f))
                    using (LinearGradientBrush lg = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, S),
                        Color.FromArgb(255, 22, 26, 40), Color.FromArgb(255, 12, 62, 104)))
                        g.FillPath(lg, bg);

                    float stroke = Math.Max(1f, S * 0.075f);
                    RectangleF body = new RectangleF(S * 0.16f, S * 0.31f, S * 0.62f, S * 0.38f);
                    float r = Math.Max(1.5f, S * 0.09f);

                    // 电池内部电量条
                    RectangleF inner = new RectangleF(body.X + stroke, body.Y + stroke,
                                                      body.Width - stroke * 2, body.Height - stroke * 2);
                    using (GraphicsPath ip = Round(inner, r * 0.6f))
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(255, 74, 222, 128)))
                    {
                        float w = inner.Width * 0.58f;
                        RectangleF part = new RectangleF(inner.X, inner.Y, Math.Max(1f, w), inner.Height);
                        g.SetClip(ip);
                        g.FillRectangle(fill, part);
                        g.ResetClip();
                    }

                    // 电池外壳
                    using (GraphicsPath shell = Round(body, r))
                    using (Pen pen = new Pen(Color.FromArgb(255, 236, 250, 255), stroke))
                        g.DrawPath(pen, shell);

                    // 正极触点
                    using (GraphicsPath nub = Round(new RectangleF(S * 0.79f, S * 0.41f, S * 0.10f, S * 0.18f), S * 0.03f))
                    using (SolidBrush nb = new SolidBrush(Color.FromArgb(255, 236, 250, 255)))
                        g.FillPath(nb, nub);
                }

                return ToDib(bmp, S);
            }
        }

        private static GraphicsPath Round(Rectangle rect, float radius)
        {
            return Round(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), radius);
        }

        private static GraphicsPath Round(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(1f, radius * 2f);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static byte[] ToDib(Bitmap bmp, int size)
        {
            int rowBytes = size * 4;
            int maskRow = ((size + 31) / 32) * 4;
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);

            w.Write(40);
            w.Write(size);
            w.Write(size * 2);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(0);
            w.Write(rowBytes * size + maskRow * size);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);

            for (int y = size - 1; y >= 0; y--)
                for (int x = 0; x < size; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }

            w.Write(new byte[maskRow * size]);
            byte[] data = ms.ToArray();
            ms.Close();
            return data;
        }
    }
}
