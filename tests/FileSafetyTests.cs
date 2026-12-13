using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public sealed class FileSafetyTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "変換 試験 " + Guid.NewGuid().ToString("N"));
    readonly DegradationEngine engine = new DegradationEngine(DegradationMap.Builtin);
    string Name(string relative) => Path.Combine(root, relative);

    string Put(string relative, string content = "髙")
    {
        string file = Name(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllBytes(file, Encoding.UTF8.GetBytes(content));
        return file;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [Fact]
    public void RecursivePlanExcludesOutputsLogsMapBackupsAndLinks()
    {
        string a = Put("入力/a 甲.txt");
        string b = Put("入力/階層/b.csv");
        var exclude = new[] { Put("入力/log.csv"), Put("入力/map.csv") };
        Put("入力/階層/tmp.csv");
        Put("入力/その他.bin");
        Put("入力/出力/a.txt");
        Put("入力/旧.txt.hash.bak");
        Put("入力/旧.jis-tmp");
        Put("外部/link.txt");
        string link = Name("入力/link");
        if (Path.DirectorySeparatorChar == '\\')
        {
            // Directory junctions work without granting symlink privileges.
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = @"/d /c mklink /J link ..\外部",
                WorkingDirectory = Name("入力"), UseShellExecute = false
            });
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
#if NET10_0_OR_GREATER
        else Directory.CreateSymbolicLink(link, Name("外部"));
#endif
        try
        {
            Assert.Throws<ArgumentException>(() => BatchPlanner.Safe(Path.Combine(link, "file")));
            var options = new BatchConversionOptions
            {
                InputDirectory = Name("入力"), Recursive = true, OutputDirectory = Name("入力/出力"),
                Reserved = exclude, Patterns = new[] { "*.txt", "*.csv", "*.bak", "*.jis-tmp" },
                Exclude = new[] { "tm?.csv" }
            };
            var jobs = BatchPlanner.Plan(options);
            Assert.Equal(new[] { Path.GetFullPath(a), Path.GetFullPath(b) }, jobs.Select(j => j.Input));
            Assert.Equal(Path.GetFullPath(Name("入力/出力/階層/b.csv")), jobs[1].Output);
            foreach (var job in jobs)
            {
                job.Execute(engine, TextEncoding.Utf8, new DegradationOptions());
                Assert.Equal("高", File.ReadAllText(job.Output));
                Assert.Equal("髙", File.ReadAllText(job.Input));
            }
            options.Recursive = false;
            options.Collision = CollisionPolicy.Skip;
            Assert.True(Assert.Single(BatchPlanner.Plan(options)).Skip);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void WildcardsUseScalarBoundariesAndOnlyMatchWholeNames()
    {
        Put("𠮷.txt");
        Put("𠮷𠮷.TxT");
        Put("a𠮷b.txt");
        Put("a𠮷b.csv");
        var plan = new BatchConversionOptions { InputDirectory = root, Overwrite = true };
        string Match(string pattern)
        {
            plan.Patterns = new[] { pattern };
            return Path.GetFileName(Assert.Single(BatchPlanner.Plan(plan)).Input);
        }
        Assert.Equal("𠮷.txt", Match("?.txt"));
        Assert.Equal("𠮷𠮷.TxT", Match("??.txt"));
        Assert.Equal("a𠮷b.csv", Match("*𠮷?*.c*"));
        Assert.Equal("a𠮷b.txt", Match("**a**?**b**.txt"));
        plan.Exclude = new[] { "𠮷*" };
        Assert.Equal("a𠮷b.txt", Match("*.txt"));
    }

    [Fact]
    public void ReservedPathsCannotBeOutputDirectories()
    {
        string target = Name("out");
        var outputs = new[] { target };
        Assert.Throws<ArgumentException>(() => BatchPlanner.ValidateOutputPaths(outputs, outputs));
        Assert.Throws<ArgumentException>(() => BatchPlanner.ValidateOutputPaths(new[] { target, target }, Array.Empty<string>()));
        Assert.Throws<ConversionException>(() => BatchPlanner.ValidateOutputPaths(outputs, new[] { Path.Combine(target, "log.txt") }));
        Assert.Throws<ConversionException>(() => BatchPlanner.ValidateOutputPaths(new[] { Path.Combine(target, "data") }, outputs));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void RejectConflictingOutputsDuringPlanning()
    {
        string a = Put("in/a/x.txt"), b = Put("in/b/x.txt");
        var plan = new BatchConversionOptions
        {
            InputDirectory = Name("in"), OutputDirectory = Name("out"), Recursive = true, Flatten = true
        };
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(plan));
        Assert.False(Directory.Exists(plan.OutputDirectory));
        plan.InputDirectory = null;
        plan.Inputs = new[] { a, b };
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(plan));
        plan.Inputs = new[] { a, a };
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(plan));
        plan.Inputs = new[] { a };
        plan.OutputDirectory = null;
        plan.Output = a;
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(plan));
        plan.Output = Name("in");
        Assert.Equal(6, Assert.Throws<ConversionException>(() => BatchPlanner.Plan(plan)).Code);
        plan.Output = Path.Combine(b, "nested.txt");
        Assert.Equal(6, Assert.Throws<ConversionException>(() => BatchPlanner.Plan(plan)).Code);
        plan.Output = Name("out/x.txt");
        plan.Reserved = new[] { plan.Output };
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(plan));
        plan.Reserved = new[] { Name("out") };
        Assert.Equal(6, Assert.Throws<ConversionException>(() => BatchPlanner.Plan(plan)).Code);
        Assert.False(Directory.Exists(Name("out")));
    }

    [Fact]
    public void OverwriteBacksUpOriginalBytesOnlyOnCommit()
    {
        string file = Put("一.txt", "髙\r\n");
        var original = File.ReadAllBytes(file);
        var job = Assert.Single(BatchPlanner.Plan(new BatchConversionOptions { Inputs = new[] { file }, Overwrite = true }));
        var dry = job.Execute(engine, TextEncoding.Utf8, new DegradationOptions(), dryRun: true);
        Assert.Equal(1, dry.Converted);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(root));
        job.Execute(engine, TextEncoding.Utf8, new DegradationOptions());
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFF高\r\n"), File.ReadAllBytes(file));
        Assert.Equal(original, File.ReadAllBytes(Assert.Single(Directory.GetFiles(root, "*.bak"))));
        job.Execute(engine, TextEncoding.Utf8Bom, new DegradationOptions());
        Assert.Equal(2, Directory.GetFiles(root, "*.bak").Length);
    }

    [Fact]
    public void DistinctDestinationRequiresExplicitPolicy()
    {
        string file = Put("in.txt"), target = Put("out.txt", "古");
        var plan = new BatchConversionOptions { Inputs = new[] { file }, Output = target };
        Assert.Equal(6, Assert.Throws<ConversionException>(() => BatchPlanner.Plan(plan)).Code);
        plan.Collision = CollisionPolicy.Skip;
        Assert.Single(BatchPlanner.Plan(plan)).Execute(engine, TextEncoding.Utf8, new DegradationOptions());
        Assert.Equal("古", File.ReadAllText(target));
        plan.Collision = CollisionPolicy.Replace;
        plan.Backup = false;
        Assert.Single(BatchPlanner.Plan(plan)).Execute(engine, TextEncoding.Utf8, new DegradationOptions());
        Assert.Equal("高", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(root, "*.bak"));
        Assert.Equal("髙", File.ReadAllText(file));
    }

    [Fact]
    public void LateCollisionDoesNotOverwrite()
    {
        string file = Put("a.txt");
        string target = Name("new.txt");
        using (var output = new AtomicFile(target))
        {
            output.Stream.WriteByte(42);
            Put("new.txt", "他の出力");
            Assert.ThrowsAny<IOException>(() => output.Commit());
        }
        Assert.Equal("他の出力", File.ReadAllText(target));
        Assert.Equal("髙", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(root, "*.jis-tmp"));
    }

    [Fact]
    public void FailureAfterStreamingPreservesExistingOutput()
    {
        string source = Put("source.txt", new string('a', 100000) + "😀");
        string target = Put("old.txt", "元データ");
        var job = Assert.Single(BatchPlanner.Plan(new BatchConversionOptions
        {
            Inputs = new[] { source }, Output = target, Collision = CollisionPolicy.Replace
        }));
        var stats = new DegradationStatistics();
        var abort = new DegradationOptions { UnmappableAction = UnmappableCharacterAction.Abort };
        var exception = Assert.Throws<ConversionException>(() => job.Execute(engine, TextEncoding.Utf8, abort, statistics: stats));
        Assert.Equal(5, exception.Code);
        Assert.Equal(100000, exception.Position);
        Assert.Equal(1, stats.Errors);
        Assert.Equal(100000, stats.Unchanged);
        File.WriteAllBytes(source, new byte[] { 255 });
        Assert.Equal(4, Assert.Throws<ConversionException>(() => job.Execute(engine, TextEncoding.Utf8, abort)).Code);
        Assert.Equal("元データ", File.ReadAllText(target));
        Assert.Equal(2, Directory.GetFiles(root).Length);
    }

    [Fact]
    public void LockedInputOrCancelledOverwriteNeverPublishes()
    {
        string path = Put("lock.txt", "髙﨑𠮷");
        var job = Assert.Single(BatchPlanner.Plan(new BatchConversionOptions { Inputs = new[] { path }, Overwrite = true }));
        var stats = new DegradationStatistics();
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<ConversionException>(() => job.Execute(engine, TextEncoding.Utf8, new DegradationOptions(), statistics: stats));
            Assert.Equal(4, error.Code);
        }
        Assert.Equal(1, stats.Errors);
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => job.Execute(engine, TextEncoding.Utf8, new DegradationOptions(),
            detail: _ => cancel.Cancel(), cancel: cancel.Token));
        Assert.Equal("髙﨑𠮷", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(root));
    }

    sealed class FailingStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Length > 0) throw new IOException("模擬ディスク容量不足");
            base.Write(buffer, offset, count);
        }
    }

    [Fact]
    public void WriteFailureRemainsDistinctFromUnmappableCharacter()
    {
        var stats = new DegradationStatistics();
        using var output = new FailingStream();
        var error = Assert.Throws<IOException>(() => engine.WriteText("髙😀", output, new DegradationOptions(), statistics: stats));
        Assert.Contains("容量不足", error.Message);
        Assert.Equal(1, stats.Replaced);
        Assert.Equal(1, stats.Errors);
    }

    [Fact]
    public void BackupFailureDoesNotReplaceSource()
    {
        string path = Put("old.txt");
        using (var save = new AtomicFile(path, replace: true))
        {
            save.Stream.WriteByte(1);
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() => save.Commit());
            }
        }
        Assert.Equal("髙", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(root, "*.jis-tmp"));
    }
}
