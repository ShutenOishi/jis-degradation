using System;
using System.IO;
using System.Linq;
using System.Text;
using JisDegradation.Core;

namespace JisDegradation.CommandLine
{
    /// <summary>Windows シェル向けコマンドの生成と、引用できない引数の復元。</summary>
    public static class ShellCommand
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>引数を UTF-8、NUL 区切り、Base64 の順で符号化する。暗号化は行わない。</summary>
        public static string Pack(string[] arguments)
        {
            if (arguments.Length == 0 || arguments.Any(x => x == null || x.Contains("\0")))
                throw new ArgumentException("引数が空、または NUL を含んでいます。");
            return Convert.ToBase64String(Utf8.GetBytes(string.Join("\0", arguments)));
        }

        /// <summary>先頭に指定された --args-file のみを一度だけ展開する。廃止された --packed には移行案内を返す。</summary>
        public static string[] Expand(string[] args)
        {
            if (args.Length == 0) return args;
            if (args[0] == "--packed")
                throw new ArgumentException("--packed は廃止されました。設定には --profile、パイプ入力には convert --input -、長大コマンド退避には --args-file を使用してください。");
            if (args[0] != "--args-file")
                return args;
            if (args.Length != 2) throw new ArgumentException("引数一式を指定してください。");
            try
            {
                string payload = File.ReadAllText(BatchPlanner.Safe(args[1]), Utf8);
                return Utf8.GetString(Convert.FromBase64String(payload)).Split('\0');
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException ||
                                       ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                throw new ArgumentException("引数の復元に失敗しました。", ex);
            }
        }

        // Windows PowerShell 5.1 can consume quotes or a trailing backslash when
        // reconstructing native argv. Never rely on its escaping in those cases.
        private static bool Plain(string s, bool powerShell, bool batch)
        {
            if (s.Length == 0 || s == "--%" || s.Any(char.IsControl) || s.Contains("\"") ||
                s.EndsWith("\\", StringComparison.Ordinal)) return false;
            if (powerShell)
                return s.IndexOfAny(new[] { '‘', '’', '‚', '‛', '“', '”', '„', '‟', '\u2028', '\u2029' }) < 0;
            return !s.Contains("%") && !s.Contains("!") && (!batch || s.All(c => c < 127));
        }

        private static string Ps(string value)
        {
            if (Plain(value, true, false))
                return "'" + value.Replace("'", "''") + "'";
            return "([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" +
                   Convert.ToBase64String(Utf8.GetBytes(value)) + "')))";
        }

        /// <summary>
        /// PowerShell または cmd.exe 用の一行を作る。script 指定時は終了コード伝播を含む。
        /// 長大な場合は Pack の内容を保存し、--args-file と絶対パスを引数に再生成する。
        /// </summary>
        public static string Format(string executable, string[] args, bool powerShell, bool script = false)
        {
            if (string.IsNullOrWhiteSpace(executable) || executable.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) >= 0 ||
                !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("実行ファイルのパスを指定してください。");
            if (args == null || args.Length == 0 || args.Any(x => x == null || x.Contains("\0")))
                throw new ArgumentException("引数が空、または NUL を含んでいます。");
            string application = Path.GetFullPath(executable);
            bool viaPowerShell = !powerShell && (!Plain(application, false, script) ||
                args.Any(x => !Plain(x, false, script)));
            bool usePs = powerShell || viaPowerShell;

            if (usePs)
            {
                int textIndex = (args[0] == "convert-text" || args[0] == "scan") ? Array.IndexOf(args, "--text") : -1;
                if (textIndex >= 0 && textIndex + 1 < args.Length && !Plain(args[textIndex + 1], true, script))
                {
                    var rewritten = (string[])args.Clone();
                    rewritten[textIndex] = "--text-base64";
                    rewritten[textIndex + 1] = Convert.ToBase64String(Utf8.GetBytes(args[textIndex + 1]));
                    args = rewritten;
                }
                string command = "& " + Ps(application) + " " + string.Join(" ", args.Select(Ps));
                if (viaPowerShell)
                {
                    string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command + "\r\nexit $LASTEXITCODE"));
                    command = "\"%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" " +
                              "-NoProfile -NonInteractive -EncodedCommand " + encoded;
                }
                else return command + (script ? "\r\nexit $LASTEXITCODE\r\n" : "");
                return Batch(command, script);
            }
            return Batch("\"" + application + "\" " + string.Join(" ", args.Select(x => "\"" + x + "\"")), script);
        }

        private static string Batch(string command, bool script) => script
            ? "@echo off\r\nsetlocal DisableDelayedExpansion\r\n" + command + "\r\nexit /b %errorlevel%\r\n"
            : command;
    }
}
