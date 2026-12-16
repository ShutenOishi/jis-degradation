using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JisDegradation.CommandLine;

/// <summary>外部依存なしの軽量 JSON 読み書きヘルパー（net48 / Native AOT 共通）。</summary>
internal static class JsonMini
{
    public static void AppendQuoted(StringBuilder sb, string value)
    {
        sb.Append('"');
        if (value != null)
        {
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
        }
        sb.Append('"');
    }

    public static string Quote(string value)
    {
        var sb = new StringBuilder();
        AppendQuoted(sb, value);
        return sb.ToString();
    }

    public static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n' || char.IsWhiteSpace(s[i])))
            i++;
    }

    public static void Expect(string s, ref int i, char c, string context = "JSON")
    {
        if (i >= s.Length || s[i] != c)
            throw new ArgumentException($"{context} 構文エラー（'{c}' が必要です。位置 {i}）");
        i++;
    }

    public static string ReadString(string s, ref int i, bool strict = false, string context = "JSON")
    {
        if (i >= s.Length || s[i] != '"')
            throw new ArgumentException($"{context} の文字列が不正です（位置 {i}）");
        i++;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '"') return sb.ToString();
            if (strict && c < 0x20)
                throw new ArgumentException($"{context} 文字列に未エスケープ制御文字があります");
            if (c == '\\')
            {
                if (i >= s.Length)
                    throw new ArgumentException($"{context} エスケープが途中で終了しました");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length)
                            throw new ArgumentException($"{context} \\u エスケープが途中で終了しました");
                        string hex = s.Substring(i, 4);
                        if (!int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                            throw new ArgumentException($"{context} \\u エスケープが不正です: \\u{hex}");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default:
                        if (strict)
                            throw new ArgumentException($"{context} エスケープが不正です: \\{e}");
                        sb.Append(e);
                        break;
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        throw new ArgumentException($"{context} 文字列が閉じていません");
    }

    public static bool ReadBool(string s, ref int i, string context = "JSON")
    {
        if (i + 4 <= s.Length && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
        if (i + 5 <= s.Length && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
        throw new ArgumentException($"{context} の真偽値が不正です");
    }

    public static int ReadInt(string s, ref int i, string context = "JSON")
    {
        int start = i;
        if (i < s.Length && s[i] == '-') i++;
        int digitsStart = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        if (i == digitsStart)
            throw new ArgumentException($"{context} 数値が不正です（位置 {start}）");
        if (i < s.Length && (s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
            throw new ArgumentException($"{context} 数値は整数で指定してください（位置 {start}）");
        string token = s.Substring(start, i - start);
        if ((token.Length > 1 && token[0] == '0') || (token.Length > 2 && token[0] == '-' && token[1] == '0'))
            throw new ArgumentException($"{context} 数値の先頭 0 は不正です（位置 {start}）");
        if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            throw new ArgumentException($"{context} 整数が範囲外です: {token}");
        return value;
    }

    public static int ReadIntOrFallback(string s, ref int i, int fallback)
    {
        int start = i;
        if (i < s.Length && s[i] == '-') i++;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        return int.TryParse(s.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
    }

    public static List<string> ReadStringArray(string s, ref int i, int maxItems = int.MaxValue, string context = "JSON")
    {
        var list = new List<string>();
        if (i >= s.Length || s[i] != '[') { SkipValue(s, ref i, context); return list; }
        i++;
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length || s[i] == ']') { if (i < s.Length) i++; break; }
            string item = ReadString(s, ref i, strict: false, context: context);
            if (list.Count < maxItems && !string.IsNullOrWhiteSpace(item))
                list.Add(item);
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ',') i++;
        }
        return list;
    }

    public static void SkipValue(string s, ref int i, string context = "JSON")
    {
        SkipWs(s, ref i);
        if (i >= s.Length) return;
        if (s[i] == '"') { ReadString(s, ref i, strict: false, context: context); return; }
        if (s[i] == '{')
        {
            i++;
            int depth = 1;
            while (i < s.Length && depth > 0)
            {
                if (s[i] == '"') ReadString(s, ref i, strict: false, context: context);
                else if (s[i] == '{') { depth++; i++; }
                else if (s[i] == '}') { depth--; i++; }
                else i++;
            }
            return;
        }
        if (s[i] == '[')
        {
            i++;
            int depth = 1;
            while (i < s.Length && depth > 0)
            {
                if (s[i] == '"') ReadString(s, ref i, strict: false, context: context);
                else if (s[i] == '[') { depth++; i++; }
                else if (s[i] == ']') { depth--; i++; }
                else i++;
            }
            return;
        }
        while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
    }

    public static Dictionary<string, object> ParseFlatObject(string json, string context = "JSON")
    {
        string s = json.Length > 0 && json[0] == '\uFEFF' ? json.Substring(1) : json;
        int i = 0;
        SkipWs(s, ref i);
        if (i >= s.Length || s[i] != '{')
            throw new ArgumentException($"{context} の先頭がオブジェクト '{{' ではありません");
        i++;
        var dict = new Dictionary<string, object>(StringComparer.Ordinal);
        SkipWs(s, ref i);
        if (i < s.Length && s[i] == '}')
        {
            i++;
            EnsureEnd(s, ref i, context);
            return dict;
        }
        while (true)
        {
            SkipWs(s, ref i);
            string key = ReadString(s, ref i, strict: true, context: context);
            if (dict.ContainsKey(key))
                throw new ArgumentException($"{context} に重複キーがあります: {key}");
            SkipWs(s, ref i);
            Expect(s, ref i, ':', context);
            SkipWs(s, ref i);
            object value = ReadScalarValue(s, ref i, context);
            dict.Add(key, value);
            SkipWs(s, ref i);
            if (i >= s.Length) throw new ArgumentException($"{context} オブジェクトが閉じていません");
            if (s[i] == ',') { i++; continue; }
            if (s[i] == '}') { i++; break; }
            throw new ArgumentException($"{context} 構文エラー（位置 {i}）");
        }
        EnsureEnd(s, ref i, context);
        return dict;
    }

    private static void EnsureEnd(string s, ref int i, string context)
    {
        SkipWs(s, ref i);
        if (i != s.Length) throw new ArgumentException($"{context} の末尾に余分な文字があります（位置 {i}）");
    }

    private static object ReadScalarValue(string s, ref int i, string context)
    {
        if (i >= s.Length) throw new ArgumentException($"{context} 値が途中で終了しました");
        char c = s[i];
        if (c == '"') return ReadString(s, ref i, strict: true, context: context);
        if (c == 't' && MatchLiteral(s, ref i, "true")) return true;
        if (c == 'f' && MatchLiteral(s, ref i, "false")) return false;
        if (c == 'n' && MatchLiteral(s, ref i, "null")) return null;
        if (c == '-' || (c >= '0' && c <= '9')) return ReadInt(s, ref i, context);
        throw new ArgumentException($"{context} 値が不正です（位置 {i}）");
    }

    private static bool MatchLiteral(string s, ref int i, string literal)
    {
        if (i + literal.Length > s.Length) return false;
        for (int k = 0; k < literal.Length; k++)
            if (s[i + k] != literal[k]) return false;
        i += literal.Length;
        return true;
    }
}
