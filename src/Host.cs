using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
#if NETFRAMEWORK
using System.Windows.Forms;
#endif

internal static class Host
{
#if NETFRAMEWORK
    [DllImport("kernel32.dll")]
    static extern bool FreeConsole();
#endif
    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int kind);
    [DllImport("kernel32.dll")]
    static extern uint GetFileType(IntPtr handle);
    [DllImport("kernel32.dll")]
    static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteFile(IntPtr handle, byte[] data, int count, out int written, IntPtr overlapped);

    // Console streams may ignore a disconnected downstream pipe. On Windows
    // check the actual write result and leave ownership of the handle to the OS.
    private sealed class PipeWriter : Stream
    {
        private readonly IntPtr handle;
        public PipeWriter(IntPtr handle) => this.handle = handle;
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (offset != 0)
            {
                var copy = new byte[count];
                Buffer.BlockCopy(buffer, offset, copy, 0, count);
                buffer = copy;
            }
            if (!WriteFile(handle, buffer, count, out int written, IntPtr.Zero) || written != count)
                throw new IOException("標準出力パイプへの書き込みに失敗しました");
        }
        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static IntPtr Pipe(int kind)
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return IntPtr.Zero;
        IntPtr handle = GetStdHandle(kind);
        return GetFileType(handle) == 3 /* FILE_TYPE_PIPE */ ? handle : IntPtr.Zero;
    }

    [STAThread]
    static int Main(string[] args)
    {
#if NETFRAMEWORK
        if (args.Length == 0)
        {
            FreeConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new JisDegradation.App.MainForm());
            return 0;
        }
#else
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
        using var stop = new CancellationTokenSource();
        var stdin = Pipe(-10);
        var stdout = Pipe(-11);
        void Cancel(object sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
            if (stdin != IntPtr.Zero) CancelIoEx(stdin, IntPtr.Zero);
            if (stdout != IntPtr.Zero) CancelIoEx(stdout, IntPtr.Zero);
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            using var errors = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
            using Stream output = stdout == IntPtr.Zero ? Console.OpenStandardOutput() : new PipeWriter(stdout);
            int code = Runner.Run(args, Console.OpenStandardInput(), output, errors, stop.Token);
            return stop.IsCancellationRequested ? 9 : code;
        }
        catch (IOException) { return stop.IsCancellationRequested ? 9 : 6; }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
