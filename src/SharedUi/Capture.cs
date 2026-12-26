using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace DisplayShot
{
    internal static class Capture
    {
        /// <summary>Copies the whole virtual desktop (every monitor, physical pixels) into a new bitmap.
        /// BitBlt from the screen DC with SRCCOPY | CAPTUREBLT, so layered windows are included.</summary>
        public static Bitmap VirtualDesktop(out Rectangle bounds)
        {
            bounds = Native.VirtualScreen;
            return CaptureRegion(bounds);
        }

        /// <summary>Copies the given screen-coordinate rectangle into a new 32bpp bitmap using BitBlt
        /// with SRCCOPY | CAPTUREBLT, validating bounds, screen DC, and BitBlt success.</summary>
        public static Bitmap CaptureRegion(Rectangle screenBounds)
        {
            if (screenBounds.Width <= 0 || screenBounds.Height <= 0)
                throw new InvalidOperationException(
                    "Capture bounds must have positive dimensions (" +
                    screenBounds.Width + "x" + screenBounds.Height + ").");

            Bitmap bmp = new Bitmap(screenBounds.Width, screenBounds.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr dst = g.GetHdc();
                    IntPtr src = IntPtr.Zero;
                    try
                    {
                        src = Native.GetDC(IntPtr.Zero);
                        if (src == IntPtr.Zero)
                            throw new InvalidOperationException("Failed to acquire the screen device context for capture.");

                        if (!Native.BitBlt(dst, 0, 0, screenBounds.Width, screenBounds.Height, src,
                                           screenBounds.X, screenBounds.Y, Native.SRCCOPY | Native.CAPTUREBLT))
                            throw new InvalidOperationException("Screen capture failed (BitBlt returned false).");
                    }
                    finally
                    {
                        if (src != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, src);
                        g.ReleaseHdc(dst);
                    }
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                throw;
            }
        }
    }
}
