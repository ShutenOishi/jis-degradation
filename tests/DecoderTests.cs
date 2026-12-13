using System.IO;
using System.Text;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class DecoderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(65536)]
    public void ThreeByteUtf8HasSameResultAcrossRefills(int size)
    {
        var engine = new DegradationEngine(DegradationMap.Builtin);
        var options = new DegradationOptions { BufferSize = size, TargetCharacterSet = CharacterSet.Unicode,
                                               OutputEncoding = TextEncoding.Utf8 };
        using var text = new MemoryStream(Encoding.UTF8.GetBytes("Aࠀက가\uD7FF\uFEFF\uFFFF髙か゚"));
        using var result = new MemoryStream();
        engine.Convert(text, result, TextEncoding.Utf8, options);
        Assert.Equal("Aࠀက가\uD7FF\uFEFF\uFFFF高か゚", Encoding.UTF8.GetString(result.ToArray()));
        foreach (var invalid in new[] { "41E08080", "41E17F80", "41E180FF", "41EDA080", "41EFBE" })
        {
            var bytes = new byte[invalid.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = System.Convert.ToByte(invalid.Substring(i * 2, 2), 16);
            using var data = new MemoryStream(bytes);
            var error = Assert.Throws<ConversionException>(() => engine.Convert(data, Stream.Null, TextEncoding.Utf8, options));
            Assert.Equal(1, error.Position);
            Assert.Equal(4, error.Code);
        }
    }
}
