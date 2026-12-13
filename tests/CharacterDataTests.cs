using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class CharacterDataTests
{
    [Fact]
    public void EveryRegisteredCp932CodeDecodesAndCanonicalizes()
    {
        using var encoded = new MemoryStream();
        using var canonical = new MemoryStream();
        var expected = new StringBuilder();
        int aliases = 0;
        for (int code = 0; code <= 65535; ++code)
        {
            int scalar = CharacterData.Decode932(code);
            if (scalar < 0) continue;
            int output = CharacterData.Encode932(scalar);
            Assert.Equal(scalar, CharacterData.Decode932(output));
            if (code != output) aliases++;
            expected.Append((char)scalar);
            if (code > 255) encoded.WriteByte((byte)(code >> 8));
            encoded.WriteByte((byte)code);
            if (output > 255) canonical.WriteByte((byte)(output >> 8));
            canonical.WriteByte((byte)output);
        }
        Assert.Equal(9800, expected.Length);
        Assert.Equal(398, aliases);
        encoded.Position = 0;
        string actual = TextCodec.Read(encoded, TextEncoding.Cp932);
        Assert.Equal(expected.ToString(), actual);
        using var reencoded = new MemoryStream();
        TextCodec.Write(reencoded, actual, TextEncoding.Cp932);
        Assert.Equal(canonical.ToArray(), reencoded.ToArray());
        Assert.Equal(0x9AD9, CharacterData.Decode932(0xEEE0));
        Assert.Equal(0xFBFC, CharacterData.Encode932(0x9AD9));
        Assert.Equal(-1, CharacterData.Encode932(0xA5));
        Assert.Equal(-1, CharacterData.Decode932(0x8540));
    }

    [Fact]
    public void AllScalarsAndCompositeCounts()
    {
        int unicode = 0, jis08 = 0, jis13 = 0, common = 0, cp932 = 0;
        for (int scalar = 0; scalar <= 0x10FFFF; scalar++)
        {
            if (scalar >= 0xD800 && scalar <= 0xDFFF)
            {
                Assert.False(CharacterData.Contains(CharacterSet.Unicode, ((char)scalar).ToString()));
                continue;
            }
            string token = char.ConvertFromUtf32(scalar);
            if (CharacterData.Contains(CharacterSet.Unicode, token)) unicode++;
            if (CharacterData.Contains(CharacterSet.JisX0208, token)) jis08++;
            if (CharacterData.Contains(CharacterSet.JisX0213, token)) jis13++;
            if (CharacterData.Common(token)) common++;
            if (CharacterData.Encode932(scalar) >= 0) cp932++;
        }
        Assert.Equal(1112064, unicode);
        Assert.Equal(6879, jis08);
        Assert.Equal(11233 - 25, jis13);
        Assert.Equal(161, common);
        Assert.Equal(9402, cp932);
        Assert.True(CharacterData.Prefix("か"));
        Assert.True(CharacterData.Composite("か\u309A"));
        Assert.True(CharacterData.Contains(CharacterSet.Unicode, "か\u309A"));
        Assert.False(CharacterData.Contains(CharacterSet.Unicode, "AB"));
    }

    [Theory]
    [InlineData("〜", true, true, -1)]
    [InlineData("～", false, true, 0x8160)]
    [InlineData("−", true, true, -1)]
    [InlineData("－", false, true, 0x817C)]
    [InlineData("𠂉", false, true, -1)]
    [InlineData("A", false, false, 0x41)]
    [InlineData("ｱ", false, false, 0xB1)]
    public void JisAndWindowsDiffer(string token, bool old, bool current, int windows)
    {
        Assert.Equal(old, CharacterData.Contains(CharacterSet.JisX0208, token));
        Assert.Equal(current, CharacterData.Contains(CharacterSet.JisX0213, token));
        Assert.Equal(windows, CharacterData.Encode932(char.ConvertToUtf32(token, 0)));
        Assert.Contains("CP932", CharacterData.Inspect(token));
    }

    [Theory]
    [InlineData("jis0208", "2188b1727a23669d647def085a551fd147786e96013e75ce580a81fe494f8b19")]
    [InlineData("jis0213", "d8724144c0707176ce0e61ac720d7ba7c33894085f738a8741ce6bfec8fe82f2")]
    [InlineData("cp932.csv", "5c3a2c8eaba74440cfbd2e846e5e29389265896b013ef3f166e4578b189679dd")]
    [InlineData("charset-comparison", "6cc8f4d22f25b150747b3e21bb3aa01f110aa72afdcdd77901fbfd6b9cccec4d")]
    public void StableReferenceCsvOnAllTargets(string name, string expected)
    {
        using var stream = new MemoryStream();
        CharacterData.Export(name, stream);
        using var sha = SHA256.Create();
        stream.Position = 0;
        Assert.Equal(expected, BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant());
    }

    [Fact]
    public void BadRequestsWriteNothing()
    {
        using var stream = new MemoryStream();
        Assert.Throws<ArgumentException>(() => CharacterData.Export("../bad", stream));
        Assert.Throws<OperationCanceledException>(() =>
            CharacterData.Export("unicode", stream, new CancellationToken(true)));
        Assert.Equal(0, stream.Length);
    }
}
