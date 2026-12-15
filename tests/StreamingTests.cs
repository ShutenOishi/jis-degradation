using System;
using System.IO;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace Tests;

public sealed class StreamingTests
{
    private sealed class FailingOutputStream : Stream
    {
        private int written;
        private readonly int failAfter;
        public int WriteCalls { get; private set; }
        public FailingOutputStream(int failAfterBytes) => failAfter = failAfterBytes;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            WriteCalls++;
            written += count;
            if (written > failAfter) throw new IOException("broken pipe");
        }
    }

    [Fact]
    public void Convert_StdinToStdout_StreamsWithoutBuffering()
    {
        byte[] payload = Encoding.UTF8.GetBytes(new string('髙', 20000));
        using var input = new MemoryStream(payload);
        using var output = new MemoryStream();
        using var error = new StringWriter();

        int code = Runner.Run(new[] { "convert", "--no-profile", "--input", "-", "--output", "-", "--stream", "--output-encoding", "utf8" },
            input, output, error, CancellationToken.None);

        Assert.Equal(0, code);
        string text = Encoding.UTF8.GetString(output.ToArray());
        Assert.Equal(new string('高', 20000), text);
        Assert.Contains("<stdin> OK", error.ToString());
    }

    [Fact]
    public void Convert_Stdout_BrokenPipeFailsImmediatelyWithCode6()
    {
        byte[] payload = Encoding.UTF8.GetBytes(new string('A', 200000));
        using var input = new MemoryStream(payload);
        using var output = new FailingOutputStream(16);
        using var error = new StringWriter();

        int code = Runner.Run(new[] { "convert", "--no-profile", "--input", "-", "--output", "-", "--stream", "--output-encoding", "utf8" },
            input, output, error, CancellationToken.None);

        Assert.Equal(6, code);
        Assert.True(output.WriteCalls >= 1);
    }

    [Fact]
    public void Convert_Stdin_DryRunWritesNothingToStdout()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("髙"));
        using var output = new MemoryStream();
        using var error = new StringWriter();

        int code = Runner.Run(new[] { "convert", "--no-profile", "--input", "-", "--output", "-", "--dry-run" },
            input, output, error, CancellationToken.None);

        Assert.Equal(0, code);
        Assert.Empty(output.ToArray());
        Assert.Contains("DryRun", error.ToString());
    }

    [Fact]
    public void Convert_Stdin_InvalidCombinationsReturnCode2()
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();

        int c1 = Runner.Run(new[] { "convert", "--no-profile", "--input", "-", "--input", "other.txt" },
            input, output, error, CancellationToken.None);
        int c2 = Runner.Run(new[] { "convert", "--no-profile", "--input", "-", "--overwrite" },
            input, output, error, CancellationToken.None);

        Assert.Equal(2, c1);
        Assert.Equal(2, c2);
    }
}
