using System;
using System.IO;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
#if NETFRAMEWORK
using System.Windows.Forms;
using System.Runtime.InteropServices;
#endif

internal static class Host
{
#if NETFRAMEWORK
    [DllImport("kernel32.dll")]
    static extern bool FreeConsole();
#endif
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
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        try
        {
            using var errors = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
            return Runner.Run(args, Console.OpenStandardInput(), Console.OpenStandardOutput(), errors, stop.Token);
        }
        catch (IOException) { return 6; }
    }
}
