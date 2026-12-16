using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

internal static class Outputs
{
    // CF_UNICODETEXT is a single, eagerly materialized format. Do not depend
    // on an OLE flush after another application has opened the clipboard.
    public static void CopyText(nint owner, string text)
    {
        var chars = (text.ReplaceLineEndings(Environment.NewLine) + '\0').ToCharArray();
        nint memory = GlobalAlloc(2, (nuint)chars.Length * 2);
        if (memory == 0) throw new ExternalException();
        try
        {
            nint address = GlobalLock(memory);
            if (address == 0) throw new ExternalException();
            try { Marshal.Copy(chars, 0, address, chars.Length); }
            finally { GlobalUnlock(memory); }
            for (int i = 0; !OpenClipboard(owner); i++)
            {
                if (i == 10) throw new ExternalException();
                Thread.Sleep(35);
            }
            try
            {
                if (!EmptyClipboard() || SetClipboardData(13, memory) == 0) throw new ExternalException();
                memory = 0; // Windows owns the allocation after SetClipboardData.
            }
            finally { CloseClipboard(); }
        }
        finally { if (memory != 0) GlobalFree(memory); }
    }

    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint handle);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    public static void Copy(Bitmap image)
    {
        // Supply a packed DIB instead of relying on WinForms' OLE bitmap
        // conversion (allocates an additional HBITMAP on each copy).
        using var rgb = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(rgb)) g.DrawImageUnscaled(image, 0, 0);
        using var bmp = new MemoryStream();
        rgb.Save(bmp, ImageFormat.Bmp);
        const int fileHeader = 14;
        using var dib = new MemoryStream(bmp.GetBuffer(), fileHeader, checked((int)bmp.Length - fileHeader), false);
        using var png = new MemoryStream();
        image.Save(png, ImageFormat.Png);
        png.Position = 0;
        var data = new DataObject();
        data.SetData(DataFormats.Dib, false, dib);
        data.SetData("PNG", false, png);
        Clipboard.SetDataObject(data, true, 8, 45);
    }

    public static void SavePng(Bitmap image, string fileName)
    {
        // A failed encode or replace must leave any existing destination intact.
        string temp = Path.Combine(Path.GetDirectoryName(fileName)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                image.Save(stream, ImageFormat.Png);
            File.Move(temp, fileName, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
