using System;

namespace JisDegradation.Core;

/// <summary>CSV セルのクォートおよび Excel 数式誤解釈対策（--excel-safe）を提供する。</summary>
public static class CsvFormatting
{
    /// <summary>先頭文字が Excel 向け安全化（先頭 ' 付与）の対象かどうかを返す。</summary>
    public static bool NeedsExcelPrefix(char first) =>
        "=+-@\r\n\t＝＋－＠".IndexOf(first) >= 0 || char.IsWhiteSpace(first);

    /// <summary>CSV セル値をエスケープして返す。</summary>
    public static string FormatCell(string value, bool excelSafe)
    {
        string s = value ?? "";
        if (excelSafe && s.Length > 0 && NeedsExcelPrefix(s[0]))
            s = "'" + s;
        if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }
}
