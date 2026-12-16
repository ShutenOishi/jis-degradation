using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace JisDegradation.Core;

/// <summary>既存の別出力への衝突方針。</summary>
public enum CollisionPolicy
{
    /// <summary>開始前にエラー。</summary>
    Fail,
    /// <summary>既存ファイルを飛ばす。</summary>
    Skip,
    /// <summary>明示置換。</summary>
    Replace
}
/// <summary>ジョブ確定用の条件。ファイル指定またはディレクトリ指定の片方を使用。</summary>
public sealed class BatchConversionOptions
{
    /// <summary>明示入力。</summary>
    public string[] Inputs { get; set; } = Array.Empty<string>();
    /// <summary>明示入力に対応する出力相対パス（--rerun-failed での階層復元用、任意）。</summary>
    public string[] ExplicitRelativePaths { get; set; }
    /// <summary>一括処理するフォルダ。</summary>
    public string InputDirectory { get; set; }
    /// <summary>明示的な単一出力。</summary>
    public string Output { get; set; }
    /// <summary>出力先ルート。</summary>
    public string OutputDirectory { get; set; }
    /// <summary>下位フォルダも処理。</summary>
    public bool Recursive { get; set; }
    /// <summary>相対階層を除去。</summary>
    public bool Flatten { get; set; }
    /// <summary>明示的な元ファイル置換。</summary>
    public bool Overwrite { get; set; }
    /// <summary>バックアップ有効。</summary>
    public bool Backup { get; set; }=true;
    /// <summary>ワイルドカードによるファイル名選択。</summary>
    public string[] Patterns { get; set; }={"*.txt","*.csv"};
    /// <summary>除外ファイル名。</summary>
    public string[] Exclude { get; set; }=Array.Empty<string>();
    /// <summary>マップと診断出力を予約する。</summary>
    public string[] Reserved { get; set; }=Array.Empty<string>();
    /// <summary>既存出力の扱い。</summary>
    public CollisionPolicy Collision { get; set; }
    /// <summary>出力を作成せず事前チェック（スキャン）のみを行う。</summary>
    public bool ScanOnly { get; set; }
}
/// <summary>計画済みファイル一件。</summary>
public sealed class FileConversion
{
    /// <summary>絶対入力パス。</summary>
    public string Input { get; internal set; }
    /// <summary>絶対出力パス。</summary>
    public string Output { get; internal set; }
    /// <summary>既存出力を維持。</summary>
    public bool Skip { get; internal set; }
    /// <summary>既存出力を置換可能。</summary>
    public bool Replace { get; internal set; }
    /// <summary>バックアップ有効。</summary>
    public bool Backup { get; internal set; }

    /// <summary>一件の入力を変換し、成功時のみ確定。失敗時は例外。</summary>
    public DegradationStatistics Execute(DegradationEngine engine,TextEncoding inputEncoding,DegradationOptions options,
        bool dryRun=false, Action<DegradationEvent> detail=null,CancellationToken cancel=default,
        IProgress<long> progress=null,DegradationStatistics statistics=null)
    {
        try
        {
            options.Validate();
            if(Skip) return new DegradationStatistics();
            cancel.ThrowIfCancellationRequested();
            BatchPlanner.Safe(Input);
            using var save=(dryRun||Output==null)?null:new AtomicFile(Output,Replace,Backup);
            FileStream file;
            try { file=File.OpenRead(Input); }
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException)
            { throw new ConversionException(4,"入力を開けません",-1,ex); }
            DegradationStatistics result;
            using(file)result=engine.Convert(file,save?.Stream??Stream.Null,inputEncoding,options,detail,cancel,progress,statistics);
            save?.Commit(cancel);
            return result;
        }
        catch
        {
            statistics?.RecordFailure();
            throw;
        }
    }
}
/// <summary>出力一覧の確定。ファイルの作成前に重複とリンクを検査する。</summary>
public static class BatchPlanner
{
    static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    /// <summary>絶対パスを返す。既存の祖先を含むリンクと Windows の特殊パスは拒否する。</summary>
    public static string Safe(string path)
    {
        if(string.IsNullOrWhiteSpace(path)) throw new ArgumentException("空のパス");
        string full=Path.GetFullPath(path);
        if(Path.DirectorySeparatorChar=='\\' && (full.StartsWith(@"\\?\") || full.StartsWith(@"\\.\") ||
            full.Substring(Path.GetPathRoot(full).Length).Split('\\').Any(x=>x.EndsWith(" ")||x.EndsWith(".")||x.Contains(":") ||
            IsReservedDeviceName(x))))
            throw new ArgumentException("特殊パスは指定できません");
        for(string p=full;p!=null;p=Path.GetDirectoryName(p))
        {
            try
            {
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new ArgumentException("リンクは指定できません");
            }
            catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
        }
        return full;
    }
    static bool IsReservedDeviceName(string segment)
    {
        int dot = segment.IndexOf('.');
        int len = dot < 0 ? segment.Length : dot;
        if (len == 3)
            return segment.StartsWith("CON", StringComparison.OrdinalIgnoreCase)
                || segment.StartsWith("NUL", StringComparison.OrdinalIgnoreCase)
                || segment.StartsWith("PRN", StringComparison.OrdinalIgnoreCase)
                || segment.StartsWith("AUX", StringComparison.OrdinalIgnoreCase);
        if (len == 4 && segment[3] >= '0' && segment[3] <= '9')
            return segment.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || segment.StartsWith("LPT", StringComparison.OrdinalIgnoreCase);
        return false;
    }
    static string ValidateRelativePath(string rel)
    {
        if(string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) || rel.IndexOf(':')>=0)
            throw new ArgumentException("不正な相対出力パスです");
        string[] segs=rel.Split(new[]{'\\','/'},StringSplitOptions.None);
        if(segs.Length==0)throw new ArgumentException("不正な相対出力パスです");
        foreach(string seg in segs)
        {
            if(string.IsNullOrEmpty(seg) || seg=="." || seg=="..")
                throw new ArgumentException("相対出力パスに不正なセグメントが含まれています");
        }
        return string.Join(Path.DirectorySeparatorChar.ToString(),segs);
    }
    static string Root(string path)=>Safe(path).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;

    /// <summary>ファイル単位で順次 Execute できる不変の一覧を返す。</summary>
    public static IReadOnlyList<FileConversion> Plan(BatchConversionOptions o,CancellationToken cancel=default)
    {
        cancel.ThrowIfCancellationRequested();
        if(!Enum.IsDefined(typeof(CollisionPolicy),o.Collision))throw new ArgumentException("衝突方針が不正です");
        var reserved=new HashSet<string>(o.Reserved.Select(Safe),Paths);
        if(reserved.Count!=o.Reserved.Length)throw new ArgumentException("診断出力・マップ重複");
        string root=o.InputDirectory==null?null:Root(o.InputDirectory);
        string dest=o.OutputDirectory==null?null:Root(o.OutputDirectory);
        int outCount=(o.Overwrite?1:0)+(o.Output!=null?1:0)+(dest!=null?1:0);
        if((root!=null)==(o.Inputs.Length>0) || (o.ScanOnly?outCount!=0:outCount!=1) ||
            (o.Output!=null && (root!=null || o.Inputs.Length!=1)) ||
            (root!=null && dest!=null && Paths.Equals(root,dest)))throw new ArgumentException("入出力の組合せが不正です");
        var inputs=new List<string>();
        if(root==null)inputs.AddRange(o.Inputs.Select(Safe));
        else
        {
            var include=o.Patterns.Select(Pattern).ToArray();
            var exclude=o.Exclude.Select(Pattern).ToArray();
            var stack=new Stack<string>();
            stack.Push(root);
            while(stack.Count>0)
            {
                foreach(string item in Directory.EnumerateFileSystemEntries(stack.Pop()))
                {
                    cancel.ThrowIfCancellationRequested();
                    var attr=File.GetAttributes(item);
                    if((attr&FileAttributes.ReparsePoint)!=0)continue;
                    if((attr&FileAttributes.Directory)!=0)
                    {
                        if(o.Recursive && !Paths.Equals(item+Path.DirectorySeparatorChar,dest))stack.Push(item);
                        continue;
                    }
                    string name=Path.GetFileName(item);
                    if(!reserved.Contains(item)&&!name.EndsWith(".bak",StringComparison.OrdinalIgnoreCase)&&
                        !name.EndsWith(".jis-tmp",StringComparison.OrdinalIgnoreCase)&&include.Any(p=>p(name)) &&
                        !exclude.Any(p=>p(name))) inputs.Add(item);
                }
            }
            inputs.Sort(Paths);
        }
        var sources=new HashSet<string>(inputs,Paths);
        var outputs=new HashSet<string>(Paths);
        if(sources.Count!=inputs.Count || sources.Overlaps(reserved))throw new ArgumentException("入力の重複または予約パスとの競合");
        if(o.ExplicitRelativePaths!=null && (root!=null || o.ExplicitRelativePaths.Length!=inputs.Count))
            throw new ArgumentException("相対出力パス指定が入力数と一致しません");
        var jobs=new List<FileConversion>();
        for(int idx=0;idx<inputs.Count;idx++)
        {
            string file=inputs[idx];
            cancel.ThrowIfCancellationRequested();
            if(!File.Exists(file))throw new ConversionException(4,"入力ファイルがありません");
            if(o.ScanOnly)
            {
                jobs.Add(new FileConversion{Input=file,Output=null});
                continue;
            }
            string relName;
            if(o.Flatten)
            {
                relName=Path.GetFileName(file);
            }
            else if(o.ExplicitRelativePaths!=null)
            {
                relName=ValidateRelativePath(o.ExplicitRelativePaths[idx]);
            }
            else
            {
                relName=root==null?Path.GetFileName(file):file.Substring(root.Length);
            }
            string target=o.Overwrite?file:Safe(o.Output??Path.Combine(dest,relName));
            if(dest!=null && !o.Overwrite && o.Output==null && !target.StartsWith(dest,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("出力先が出力フォルダー外を指しています");
            if(!outputs.Add(target) || reserved.Contains(target) || (!o.Overwrite&&sources.Contains(target)))
                throw new ArgumentException("出力先の重複または自己参照");
            bool exists=File.Exists(target);
            if(!o.Overwrite&&exists&&o.Collision==CollisionPolicy.Fail)
                throw new ConversionException(6,"出力先が既に存在します");
            jobs.Add(new FileConversion{Input=file,Output=target,Backup=o.Backup,
                Replace=o.Overwrite || (exists&&o.Collision==CollisionPolicy.Replace),
                Skip=!o.Overwrite && exists&&o.Collision==CollisionPolicy.Skip});
        }
        CheckDirectories(outputs,reserved);
        return jobs.AsReadOnly();
    }

    /// <summary>出力・予約パスの重複、ファイルとディレクトリの競合を作成前に調べる。</summary>
    public static void ValidateOutputPaths(IEnumerable<string> outputs,IEnumerable<string> reserved)
    {
        var files=new HashSet<string>(Paths);
        var other=new HashSet<string>(Paths);
        foreach(string path in outputs)
            if(!files.Add(Safe(path)))throw new ArgumentException("出力先の重複");
        foreach(string path in reserved)
        {
            string full=Safe(path);
            if(!other.Add(full)||files.Contains(full))throw new ArgumentException("予約パスの重複");
        }
        CheckDirectories(files,other);
    }

    static void CheckDirectories(HashSet<string> outputs,HashSet<string> reserved)
    {
        // A path cannot be both a file (including a report) and another job's parent directory.
        var checkedDirectories=new HashSet<string>(Paths);
        foreach(string file in outputs.Concat(reserved))
        {
            bool output=outputs.Contains(file);
            if(output&&Directory.Exists(file))throw new ConversionException(6,"出力先はディレクトリです");
            for(string dir=Path.GetDirectoryName(file);dir!=null&&checkedDirectories.Add(dir);dir=Path.GetDirectoryName(dir))
            {
                if(outputs.Contains(dir)||reserved.Contains(dir)||(output&&File.Exists(dir)))
                    throw new ConversionException(6,"出力フォルダとファイルが競合しています");
            }
        }
    }
    // '?' consumes one scalar. Only the most recent '*' needs a retry position.
    static Func<string,bool> Pattern(string pattern)
    {
        if(pattern==null)throw new ArgumentNullException(nameof(pattern));
        for(int i=0;i<pattern.Length;)i+=ScalarLength(pattern,i);
        return name=>
        {
            int p=0,n=0,retry=-1,matched=0;
            while(n<name.Length)
            {
                if(p<pattern.Length&&pattern[p]=='*')
                {
                    retry=++p;
                    matched=n;
                    continue;
                }
                int length=ScalarLength(name,n);
                if(p<pattern.Length && (pattern[p]=='?' ||
                    (ScalarLength(pattern,p)==length && string.Compare(name,n,pattern,p,length,StringComparison.OrdinalIgnoreCase)==0)))
                {
                    p+=pattern[p]=='?'?1:length;
                    n+=length;
                }
                else
                {
                    if(retry<0)return false;
                    matched+=ScalarLength(name,matched);
                    n=matched;
                    p=retry;
                }
            }
            while(p<pattern.Length&&pattern[p]=='*')p++;
            return p==pattern.Length;
        };
    }
    static int ScalarLength(string text,int position)=>char.ConvertToUtf32(text,position)>65535?2:1;
}
/// <summary>同一ディレクトリの一時出力。Commit せずに破棄すると一時ファイルを削除。</summary>
public sealed class AtomicFile : IDisposable
{
    readonly string path,temp;
    readonly bool replace,backup;
    bool committed;
    /// <summary>一時ストリーム。Commit 前に閉じないこと。</summary>
    public FileStream Stream { get; }
    /// <summary>作成したバックアップ名。</summary>
    public string BackupPath { get; private set; }
    /// <summary>既存出力は明示時だけ置換可能。</summary>
    public AtomicFile(string output,bool replace=false,bool backup=true)
    {
        path=BatchPlanner.Safe(output);
        this.replace=replace; this.backup=backup;
        if(!replace&&File.Exists(path))throw new IOException("出力先が既に存在します");
        string dir=Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".jis-tmp");
        Stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    }
    /// <summary>永続化を要求してから Move または Replace する。非原子的な再試行なし。</summary>
    public void Commit(CancellationToken cancel=default)
    {
        Stream.Flush(true);
        Stream.Dispose();
        cancel.ThrowIfCancellationRequested();
        BatchPlanner.Safe(path);
        if(replace)
        {
            if(backup)
            {
                BackupPath=path+"."+Guid.NewGuid().ToString("N")+".bak";
                File.Copy(path,BackupPath,false);
            }
            cancel.ThrowIfCancellationRequested();
            File.Replace(temp,path,null);
        }
        else File.Move(temp,path);
        committed=true;
    }
    /// <summary>未確定出力を破棄。</summary>
    public void Dispose()
    {
        try {Stream.Dispose();}
        finally {if(!committed)File.Delete(temp);}
    }
}
