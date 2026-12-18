using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class MakeIcon
{
    static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        GraphicsPath p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Pen RoundPen(Color c, float w)
    {
        Pen p = new Pen(c, w);
        p.StartCap = LineCap.Round;
        p.EndCap = LineCap.Round;
        p.LineJoin = LineJoin.Round;
        return p;
    }

    static Bitmap Render(int size)
    {
        int ss = 4;
        int S = size * ss;
        Bitmap b = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float m = S * 0.041f;
            float r = S * 0.214f;
            using (GraphicsPath bgPath = RoundRect(m, m, S - 2 * m, S - 2 * m, r))
            using (LinearGradientBrush bg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, S), Color.FromArgb(255, 9, 24, 48), Color.FromArgb(255, 16, 53, 94)))
            {
                g.FillPath(bg, bgPath);
                // clip inner decoration
                g.SetClip(bgPath);
                using (LinearGradientBrush shine = new LinearGradientBrush(new PointF(0, 0), new PointF(S, S), Color.FromArgb(34, 56, 189, 248), Color.FromArgb(0, 56, 189, 248)))
                {
                    PointF[] pts = new PointF[] { new PointF(0, S * 0.08f), new PointF(0, S * 0.40f), new PointF(S, S * 0.86f), new PointF(S, S * 0.58f) };
                    g.FillPolygon(shine, pts);
                }
                g.ResetClip();

                // rim
                using (Pen rim = new Pen(Color.FromArgb(200, 56, 189, 248), S * 0.014f))
                    g.DrawPath(rim, bgPath);
                using (GraphicsPath rim2 = RoundRect(S * 0.070f, S * 0.070f, S * 0.860f, S * 0.860f, S * 0.186f))
                using (Pen inner = new Pen(Color.FromArgb(40, 148, 226, 255), S * 0.006f))
                    g.DrawPath(inner, rim2);
            }

            // power glyph
            float cx = S * 0.5f, cy = S * 0.522f;
            float rr = S * 0.228f;
            RectangleF ring = new RectangleF(cx - rr, cy - rr, rr * 2, rr * 2);

            // glow passes
            for (int i = 0; i < 4; i++)
            {
                float gw = S * (0.11f - i * 0.018f);
                int alpha = 12 + i * 10;
                using (Pen gp = RoundPen(Color.FromArgb(alpha, 34, 211, 238), gw))
                {
                    g.DrawArc(gp, ring, -48, 276);
                    g.DrawLine(gp, cx, cy - S * 0.292f, cx, cy - S * 0.035f);
                }
            }

            using (Pen ringPen = RoundPen(Color.FromArgb(255, 224, 247, 255), S * 0.058f))
            {
                g.DrawArc(ringPen, ring, -48, 276);
                g.DrawLine(ringPen, cx, cy - S * 0.292f, cx, cy - S * 0.035f);
            }

            // green status dot
            float dx = S * 0.792f, dy = S * 0.792f;
            using (SolidBrush dark = new SolidBrush(Color.FromArgb(255, 10, 29, 48)))
                g.FillEllipse(dark, dx - S * 0.086f, dy - S * 0.086f, S * 0.172f, S * 0.172f);
            using (SolidBrush green = new SolidBrush(Color.FromArgb(255, 52, 211, 153)))
                g.FillEllipse(green, dx - S * 0.062f, dy - S * 0.062f, S * 0.124f, S * 0.124f);
        }
        Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g2 = Graphics.FromImage(result))
        {
            g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g2.SmoothingMode = SmoothingMode.AntiAlias;
            g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g2.CompositingQuality = CompositingQuality.HighQuality;
            g2.DrawImage(b, new Rectangle(0, 0, size, size), new Rectangle(0, 0, S, S), GraphicsUnit.Pixel);
        }
        b.Dispose();
        return result;
    }

    static void Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : ".";
        Directory.CreateDirectory(dir);
        int[] sizes = new int[] { 256, 128, 64, 48, 32, 24, 20, 16 };
        List<byte[]> blobs = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap bmp = Render(s))
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                blobs.Add(ms.ToArray());
            }
        }
        using (Bitmap preview = Render(256))
            preview.Save(Path.Combine(dir, "icon_preview.png"), ImageFormat.Png);

        string ico = Path.Combine(dir, "app.ico");
        using (FileStream fs = new FileStream(ico, FileMode.Create))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write(blobs[i].Length);
                w.Write(offset);
                offset += blobs[i].Length;
            }
            foreach (byte[] blob in blobs) w.Write(blob);
        }
        Console.WriteLine("icon saved " + new FileInfo(ico).Length);
    }
}
