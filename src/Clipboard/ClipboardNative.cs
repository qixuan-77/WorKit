using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit;

internal static class ClipboardNative
{
    [DllImport("user32")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] internal static extern nint GetClipboardOwner();
    [DllImport("user32")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint handle);
    [DllImport("kernel32")] private static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint handle);

    // Only called on a worker thread. Never hold the clipboard while decoding,
    // encrypting, or waiting for another component to process the content.
    private static bool Open(nint owner, Func<bool> current)
    {
        for (int attempt = 0; attempt < 10 && current(); attempt++)
        {
            if (OpenClipboard(owner)) return true;
            Thread.Sleep(12 + 6 * attempt);
        }
        return false;
    }

    internal static ClipboardSnapshot? Read(ClipboardFormats formats, nint writer,
        uint sequence, Func<bool> enabled)
    {
        bool Current() => enabled() && sequence == GetClipboardSequenceNumber();
        if (!Open(0, Current))
        {
            if (Current()) throw new ExternalException();
            return null;
        }
        try
        {
            if (!Current() || GetClipboardOwner() == writer) return null;
            return formats.Read(IsClipboardFormatAvailable, (format, limit) =>
            {
                if (!enabled()) return null;
                nint handle = GetClipboardData(format);
                if (handle == 0 || !enabled()) return null;
                nuint length = GlobalSize(handle);
                if (length == 0 || length > (nuint)limit) throw new InvalidDataException();
                nint pointer = GlobalLock(handle);
                if (pointer == 0) return null;
                try
                {
                    byte[] copy = new byte[(int)length];
                    Marshal.Copy(pointer, copy, 0, copy.Length);
                    return copy;
                }
                finally { GlobalUnlock(handle); }
            });
        }
        finally { CloseClipboard(); }
    }

    // Allocate everything before EmptyClipboard. Publish an exclusion marker
    // first so replay never feeds a history listener, even on partial failure.
    internal static uint Write(ClipboardFormats formats, nint writer, ClipContent content,
        uint originalSequence, CancellationToken cancellation)
    {
        if (writer == 0 || formats.Exclude == 0 || content.Png != null && formats.Png == 0)
            throw new ExternalException();
        using var marker = new Block([1, 0, 0, 0]);
        using var payload = new Block(content.Png ?? EncodeText(content.Text!));
        using var dib = content.Png == null ? null : new Block(EncodeDib(content));
        bool Current() => !cancellation.IsCancellationRequested && GetClipboardSequenceNumber() == originalSequence;
        if (!Open(writer, Current)) throw new ExternalException();
        bool closed;
        try
        {
            if (!Current() || !EmptyClipboard()) throw new ExternalException();
            marker.Submit(formats.Exclude);
            payload.Submit(content.Png == null ? ClipboardFormats.Unicode : formats.Png);
            dib?.Submit(ClipboardFormats.Dib);
        }
        finally { closed = CloseClipboard(); }
        if (!closed) throw new ExternalException();
        // Windows may synthesize additional formats at close. The caller also
        // checks the writer HWND before using this stamp.
        return GetClipboardSequenceNumber();
    }

    internal static byte[] EncodeText(string text)
    {
        var data = new byte[checked(text.Length * 2 + 2)];
        Encoding.Unicode.GetBytes(text, data);
        return data;
    }

    internal static byte[] EncodeDib(ClipContent content)
    {
        // Preserve original bytes in the PNG format; provide opaque RGB for
        // older receivers which do not understand PNG or alpha masks.
        using var source = content.DecodeImage();
        return EncodeDib(source);
    }

    private static byte[] EncodeDib(Bitmap source)
    {
        using var rgb = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(rgb))
        {
            graphics.Clear(Color.White);
            graphics.DrawImageUnscaled(source, 0, 0);
        }
        using var bmp = new MemoryStream();
        rgb.Save(bmp, ImageFormat.Bmp);
        return bmp.GetBuffer().AsSpan(14, checked((int)bmp.Length - 14)).ToArray();
    }

    // Results are new copies, unlike history replay. The prompt's HWND owns
    // them, so the ordinary monitor records one item if recording is enabled.
    // Stage both formats off the UI thread before touching the clipboard.
    internal static async Task<bool> CopyImageAsync(Bitmap image, nint owner, uint expected, CancellationToken token)
    {
        if (owner == 0) throw new ExternalException();
        if (!IsCurrent(expected, GetClipboardSequenceNumber())) return false;
        var format = ClipboardFormats.Register().Png;
        using var png = await Task.Run(() =>
        {
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            return new Block(stream.ToArray());
        }, token);
        using var dib = await Task.Run(() => new Block(EncodeDib(image)), token);
        for (int i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            if (OpenClipboard(owner)) break;
            if (i == 9) throw new ExternalException();
            await Task.Delay(40, token);
        }
        try
        {
            // Recheck under exclusive ownership. No yields between this
            // comparison and the single publication of the result.
            token.ThrowIfCancellationRequested();
            if (!IsCurrent(expected, GetClipboardSequenceNumber())) return false;
            if (!EmptyClipboard()) throw new ExternalException();
            dib.Submit(ClipboardFormats.Dib);
            // DIB is sufficient even if Windows cannot accept another format.
            if (format != 0)
                try { png.Submit(format); }
                catch (ExternalException) { }
            return true;
        }
        finally { CloseClipboard(); }
    }

    internal static bool IsCurrent(uint expected, uint actual) => expected != 0 && actual == expected;

    private sealed class Block : IDisposable
    {
        private nint _handle;

        public Block(byte[] data)
        {
            const uint MoveableZeroed = 0x42;
            _handle = GlobalAlloc(MoveableZeroed, (nuint)data.Length);
            if (_handle == 0) throw new OutOfMemoryException();
            try
            {
                nint pointer = GlobalLock(_handle);
                if (pointer == 0) throw new ExternalException();
                try { Marshal.Copy(data, 0, pointer, data.Length); }
                finally { GlobalUnlock(_handle); }
            }
            catch { Dispose(); throw; }
        }

        public void Submit(uint format)
        {
            if (SetClipboardData(format, _handle) == 0) throw new ExternalException();
            _handle = 0; // Ownership transferred to Windows.
        }

        public void Dispose()
        {
            if (_handle != 0) _handle = GlobalFree(_handle);
        }
    }
}
