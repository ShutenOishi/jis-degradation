using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using JisDegradation.Core;
using JisDegradation.Reporting;

namespace JisDegradation.CommandLine;

internal sealed class Conversion : IProgress<long>
{
    readonly Arguments a;
    readonly DegradationMap map;
    readonly DegradationEngine engine;
    readonly Stream input,output;
    readonly TextWriter error;
    readonly CancellationToken cancel;
    readonly IProgress<string> progress;
    readonly DegradationOptions options;
    readonly TextEncoding encoding;
    readonly Report report;
    readonly string[] reserved;
    readonly List<SummaryJson.FileEntry> jsonEntries;
    readonly HashSet<string> suggestTokens;
    readonly bool dry,isScan,failOnChanges,anonymous,verbose;
    readonly int jobsCount;
    int shown;
    string current;
    internal static void ValidateArguments(Arguments a)
    {
        a.Options().Validate();
        Arguments.EncodingOf(a.Str("input-encoding",p=>p.InputEncoding,"utf8"));
        a.Jobs();
        a.PdfLimit();
        string mapPath=a.MapPath();
        var reserved=new[]{a.ArgumentFile,mapPath=="builtin"?null:mapPath,a.Get("log"),a.Get("csv-log"),a.Get("pdf"),a.Get("summary-json"),a.Get("suggest-map-csv"),a.Get("rerun-failed")}
            .Concat(a.LoadedProfilePaths)
            .Where(x=>x!=null).Select(BatchPlanner.Safe).ToArray();
        if(reserved.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=reserved.Length)throw new ArgumentException("予約パス重複");
        if(a.Command=="convert-text" || (a.Command=="scan" && (a.Has("text") || a.Has("text-base64"))))a.TextInput();
        if(a.Command=="scan" && (a.Has("text") || a.Has("text-base64")) && (a.Has("input") || a.Has("input-dir")))
            throw new ArgumentException("入出力の指定が不正です");
    }

    public Conversion(Arguments a,DegradationMap map,Stream input,Stream output,TextWriter error,CancellationToken cancel,IProgress<string> progress)
    {
        this.a=a;this.map=map;this.input=input;this.output=output;this.error=error;this.cancel=cancel;this.progress=progress;
        engine=new DegradationEngine(map);
        options=a.Options();
        options.Validate();
        encoding=Arguments.EncodingOf(a.Str("input-encoding",p=>p.InputEncoding,"utf8"));
        isScan=a.Command=="scan";
        dry=isScan || a.Has("dry-run");
        failOnChanges=isScan && a.Has("fail-on-changes") && !a.Has("no-fail-on-changes");
        anonymous=a.IsAnonymous;verbose=a.IsVerbose;
        jobsCount=a.Jobs();
        int limit=a.PdfLimit();
        bool isTextInput=a.Command=="convert-text" || (isScan && (a.Has("text") || a.Has("text-base64")));
        jsonEntries=a.Has("summary-json")?new List<SummaryJson.FileEntry>():null;
        suggestTokens=a.Has("suggest-map-csv")?new HashSet<string>(StringComparer.Ordinal):null;
        report=new Report{DetailLimit=limit,Version=Runner.Version,Runtime=Runner.Runtime,CharsetVersion=CharacterData.Version,
            Map=map.Version,MapHash=map.Sha256,Conditions=(isTextInput?"Text":encoding.ToString())+" → "+
                (isScan?"Scan":options.OutputEncoding.ToString())+" / "+options.TargetCharacterSet+" / "+options.UnmappableAction+
                (options.UnmappableAction==UnmappableCharacterAction.Replace?" "+CharacterSetValidator.Points(options.ReplacementCharacter):"")+
                (isScan?" / Scan":dry?" / Dry Run":"")};
        string mapPath=a.MapPath();
        reserved=new[]{a.ArgumentFile,mapPath=="builtin"?null:mapPath,a.Get("log"),a.Get("csv-log"),a.Get("pdf"),a.Get("summary-json"),a.Get("suggest-map-csv"),a.Get("rerun-failed")}
            .Concat(a.LoadedProfilePaths)
            .Where(x=>x!=null).Select(BatchPlanner.Safe).ToArray();
        if(reserved.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=reserved.Length)throw new ArgumentException("予約パス重複");
    }

    public void Report(long value)=>progress?.Report(current+"  "+value+" bytes");

    public int Run()
    {
        bool hasRerun=a.Has("rerun-failed");
        var files=hasRerun?SummaryJson.ReadFailedPaths(a.Get("rerun-failed")):a.All("input");
        string folder=a.Get("input-dir");
        bool text=a.Command=="convert-text" || (isScan && (a.Has("text") || a.Has("text-base64")));
        if(text)a.TextInput();
        if(isScan && text && (files.Length>0 || folder!=null || hasRerun))throw new ArgumentException("入出力の指定が不正です");
        bool overwrite=!text && !isScan && a.IsOverwrite;
        if(overwrite && (a.Has("output") || a.Has("output-dir") || a.Has("collision")))
            throw new ArgumentException("競合する指定です（プロファイルの overwrite を無効にするには --no-overwrite を指定してください）");
        bool stdin=folder==null&&((files.Length==0 && !hasRerun)||files.Contains("-"));
        if(a.Command=="convert" && !stdin && !a.Has("output") && !a.Has("output-dir") && !overwrite)
            throw new ArgumentException("ファイル・フォルダー変換では出力先（--output / --output-dir / --overwrite）を指定してください（事前検査のみ行う場合は scan を使用してください）");
        string target=isScan?"-":a.Get("output",a.Has("output-dir")||overwrite?null:"-");
        bool stdout=!isScan && target=="-";
        bool simple=isScan ? (stdin || text) : (stdin || stdout);
        if((files.Contains("-") && (files.Length!=1 || folder!=null)) ||
            (!isScan && simple && (files.Length>1||folder!=null||a.Has("output-dir")||overwrite))||
            (folder==null&&(a.Has("recursive")||a.Has("pattern")||a.Has("exclude")||a.Has("flatten")))||
            (a.Has("output-dir")&&a.Has("output")))throw new ArgumentException("入出力の指定が不正です");
        var policy=a.Str("collision",p=>p.Collision,"fail") switch
        {
            "fail"=>CollisionPolicy.Fail,"skip"=>CollisionPolicy.Skip,"replace"=>CollisionPolicy.Replace,
            _=>throw new ArgumentException("衝突方針が不正です")
        };
        bool backup=a.IsBackup;
        IReadOnlyList<FileConversion> jobs=null;
        if(hasRerun && files.Length==0)
        {
            if(!a.IsQuiet)error.WriteLine("再実行対象の失敗ファイルはありません（0件）。");
            using(var earlyTxt=a.Has("log")?new AtomicFile(a.Get("log")):null)
            using(var earlyCsv=a.Has("csv-log")?new AtomicFile(a.Get("csv-log")):null)
            {
                using(var earlyLog=earlyTxt==null?null:new ConversionLog(earlyTxt.Stream,false))
                using(var earlyTable=earlyCsv==null?null:new ConversionLog(earlyCsv.Stream,true,a.IsExcelSafe)) { }
                earlyTxt?.Commit(cancel);earlyCsv?.Commit(cancel);
            }
            int earlyCode=0;
            WriteSideOutputs(ref earlyCode);
            return earlyCode;
        }
        string source=stdin?(text?"<text>":"<stdin>"):folder==null?files[0]:folder;
        if(!simple)
        {
            var plan=new BatchConversionOptions{Inputs=files,InputDirectory=folder,Output=isScan?null:target,OutputDirectory=isScan?null:a.Get("output-dir"),
                Recursive=a.Has("recursive"),Flatten=a.Has("flatten"),Overwrite=overwrite,Backup=backup,
                Reserved=reserved,Collision=policy,Exclude=a.All("exclude"),ScanOnly=isScan};
            if(a.Has("pattern"))plan.Patterns=a.All("pattern");
            try { jobs=BatchPlanner.Plan(plan,cancel); }
            catch(DirectoryNotFoundException ex) { throw new ConversionException(4,"入力フォルダーがありません",-1,ex); }
        }
        else
        {
            if(!stdin)
            {
                source=BatchPlanner.Safe(source);
                if(!File.Exists(source))throw new ConversionException(4,"入力ファイルがありません");
            }
            if(!stdout)target=BatchPlanner.Safe(target);
            if((!stdin && reserved.Contains(source,StringComparer.OrdinalIgnoreCase)) ||
                (!stdout && reserved.Contains(target,StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("マップ・診断と入出力が競合しています");
            BatchPlanner.ValidateOutputPaths(stdout?Array.Empty<string>():new[]{target},reserved);
            if(!stdout && File.Exists(target) && policy==CollisionPolicy.Fail)throw new IOException("出力先が既に存在します");
        }
        int count=jobs?.Count??1;
        if(a.Has("list"))
        {
            for(int i=0;i<count;i++)error.WriteLine(anonymous?"#"+(i+1):isScan?(jobs?[i].Input??source):(jobs?[i].Input??source)+" → "+(jobs?[i].Output??target));
            error.WriteLine(count+"件");
            return 0;
        }
        using var txt=a.Has("log")?new AtomicFile(a.Get("log")):null;
        using var csv=a.Has("csv-log")?new AtomicFile(a.Get("csv-log")):null;
        int code=0;
        using(var log=txt==null?null:new ConversionLog(txt.Stream,false))
        using(var table=csv==null?null:new ConversionLog(csv.Stream,true,a.IsExcelSafe))
        {
            if(jobsCount>1 && count>1 && !simple && jobs!=null)
            {
                code=RunParallel(jobs,log,table);
            }
            else
            {
                for(int i=0;i<count;i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var job=jobs?[i];
                    string file=job?.Input??source;
                    current=anonymous?"#"+(i+1):file;
                    string destination=anonymous?current:isScan?"(scan)":job?.Output??target;
                    progress?.Report((i+1)+"/"+count+" "+current);
                    var s=new DegradationStatistics();
                    var watch=Stopwatch.StartNew();
                    string result=isScan?"Scan":dry?"DryRun":"OK";
                    bool success=true;
                    long bytes=-1;
                    void Event(DegradationEvent e)
                    {
                        if(suggestTokens!=null && e.Type!=DegradationEventType.Converted)suggestTokens.Add(e.Source);
                        if(a.Has("pdf"))report.AddDetail(current,e);
                        if(a.IsDetailed){log?.Detail(current,e);table?.Detail(current,e);}
                        if(verbose && shown<500)
                        {
                            shown++;
                            error.WriteLine(e.Line+"行 "+e.Column+"列 "+Runner.Display(e.Source)+" → "+
                                Runner.Display(e.Output)+" "+e.Type+" "+e.Reason);
                        }
                    }
                    Action<DegradationEvent> detail=verbose||a.Has("pdf")||a.IsDetailed||suggestTokens!=null?Event:null;
                    try
                    {
                        if(!stdin && File.Exists(file))bytes=new FileInfo(file).Length;
                        if(job!=null)
                        {
                            if(job.Skip)result="Skip";
                            else job.Execute(engine,encoding,options,dry,detail,cancel,this,s);
                        }
                        else if(!stdout && File.Exists(target) && policy==CollisionPolicy.Skip)result="Skip";
                        else
                        {
                            using var data=!stdin?Open(file):null;
                            using var save=dry||stdout?null:new AtomicFile(target,File.Exists(target)&&policy==CollisionPolicy.Replace,backup);
                            bool useSpool=!dry && stdout && !a.Has("stream");
                            using var spool=useSpool?new FileStream(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")),
                                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose):null;
                            Stream dest=save?.Stream??spool??(dry?Stream.Null:output);
                            if(text)engine.WriteText(a.TextInput(),dest,options,detail,cancel,s);
                            else engine.Convert(data??input,dest,encoding,options,detail,cancel,this,s);
                            save?.Commit(cancel);
                            if(spool!=null)
                            {
                                spool.Position=0;
                                byte[] block=new byte[65536];
                                int n;
                                while((n=spool.Read(block,0,block.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(block,0,n);}
                            }
                            if(!dry && stdout)output.Flush();
                        }
                        if(code==0 && ((s.Replaced+s.Removed>0 && !a.IsWarningsAsSuccess) || (failOnChanges && s.Converted+s.Replaced+s.Removed>0)))code=1;
                    }
                    catch(Exception e) when(Runner.Code(e)!=99 && !(e is OperationCanceledException))
                    {
                        int failure=Runner.Code(e);
                        s.RecordFailure();
                        code=count>1?7:failure;
                        success=false;
                        result="Failed "+failure;
                        error.WriteLine(current+" "+result+" "+(anonymous && !(e is ConversionException)?e.GetType().Name:e.Message));
                    }
                    watch.Stop();
                    report.Files.Add(new ReportFile{Path=current,Success=success,Statistics=s,Result=result,Elapsed=watch.Elapsed});
                    jsonEntries?.Add(new SummaryJson.FileEntry{Path=current,Destination=destination,Result=result,Success=success,ElapsedMs=(long)watch.Elapsed.TotalMilliseconds,Statistics=s});
                    foreach(var writer in new[]{log,table})
                        writer?.Summary(Runner.Runtime,Runner.Version,report.Conditions,map,current,destination,bytes,watch.Elapsed,result,s);
                    if(!a.IsQuiet)error.WriteLine(current+" "+result+" 入力 "+s.Tokens+" 無変換 "+s.Unchanged+" 適用 "+s.Mapped+
                        " 縮退 "+s.Converted+" 代替 "+s.Replaced+" 削除 "+s.Removed);
                    if(!success&&!a.IsContinueOnError)break;
                }
            }
        }
        txt?.Commit(cancel);csv?.Commit(cancel);
        WriteSideOutputs(ref code);
        return code;
    }

    private void WriteSideOutputs(ref int code)
    {
        if(a.Has("pdf"))
        {
            try
            {
                using var pdf=new AtomicFile(a.Get("pdf"));
                PdfReport.Write(pdf.Stream,report,cancel);
                pdf.Commit(cancel);
            }
            catch(Exception e) when(!(e is OperationCanceledException))
            {
                error.WriteLine("PDF作成失敗 "+(anonymous?e.GetType().Name:e.Message));
                if(code<=1)code=8;
            }
        }
        if(a.Has("summary-json"))
        {
            try
            {
                using var js=new AtomicFile(a.Get("summary-json"));
                SummaryJson.Write(js.Stream,a.Command,code,dry,map,report.Conditions,jsonEntries,cancel);
                js.Commit(cancel);
            }
            catch(Exception e) when(!(e is OperationCanceledException))
            {
                error.WriteLine("JSONサマリー作成失敗 "+(anonymous?e.GetType().Name:e.Message));
                if(code<=1)code=8;
            }
        }
        if(suggestTokens!=null)
        {
            try
            {
                WriteSuggestMapCsv();
            }
            catch(Exception e) when(!(e is OperationCanceledException))
            {
                error.WriteLine("提案マップCSV作成失敗 "+(anonymous?e.GetType().Name:e.Message));
                if(code<=1)code=8;
            }
        }
    }
    private sealed class JobOutcome
    {
        public string Current;
        public string Destination;
        public long Bytes;
        public TimeSpan Elapsed;
        public string Result;
        public bool Success;
        public string FailureMessage;
        public DegradationStatistics Stats;
        public List<DegradationEvent> Events;
    }

    private int RunParallel(IReadOnlyList<FileConversion> jobs,ConversionLog log,ConversionLog table)
    {
        int count=jobs.Count;
        int workerCount=Math.Min(jobsCount,count);
        bool continueOnError=a.IsContinueOnError;
        bool needAllEvents=a.Has("pdf")||a.IsDetailed||suggestTokens!=null;
        bool needEvents=needAllEvents||verbose;
        var outcomes=new JobOutcome[count];
        var gate=new object();
        int nextIndex=0,workersDone=0,stop=0;
        Exception fatal=null;

        var workers=new Task[workerCount];
        for(int w=0;w<workerCount;w++)
        {
            workers[w]=Task.Run(()=>
            {
                try
                {
                    while(true)
                    {
                        if(Volatile.Read(ref stop)!=0 || cancel.IsCancellationRequested)break;
                        int i=Interlocked.Increment(ref nextIndex)-1;
                        if(i>=count)break;
                        var job=jobs[i];
                        string file=job.Input;
                        string cur=anonymous?"#"+(i+1):file;
                        string dest=anonymous?cur:isScan?"(scan)":job.Output;
                        var s=new DegradationStatistics();
                        var watch=Stopwatch.StartNew();
                        string result=isScan?"Scan":dry?"DryRun":"OK";
                        bool success=true;
                        string failureMsg=null;
                        long bytes=-1;
                        List<DegradationEvent> events=needEvents?new List<DegradationEvent>():null;
                        Action<DegradationEvent> detail=null;
                        if(needEvents)
                        {
                            detail=e=>
                            {
                                if(needAllEvents || events.Count<500)events.Add(e);
                            };
                        }
                        try
                        {
                            if(File.Exists(file))bytes=new FileInfo(file).Length;
                            if(job.Skip)result="Skip";
                            else job.Execute(engine,encoding,options,dry,detail,cancel,null,s);
                        }
                        catch(Exception e) when(Runner.Code(e)!=99 && !(e is OperationCanceledException))
                        {
                            int failure=Runner.Code(e);
                            s.RecordFailure();
                            success=false;
                            result="Failed "+failure;
                            failureMsg=anonymous && !(e is ConversionException)?e.GetType().Name:e.Message;
                            if(!continueOnError)Interlocked.Exchange(ref stop,1);
                        }
                        catch(Exception e)
                        {
                            Interlocked.CompareExchange(ref fatal,e,null);
                            Interlocked.Exchange(ref stop,1);
                            break;
                        }
                        finally
                        {
                            watch.Stop();
                        }
                        var outcome=new JobOutcome
                        {
                            Current=cur,Destination=dest,Bytes=bytes,Elapsed=watch.Elapsed,
                            Result=result,Success=success,FailureMessage=failureMsg,Stats=s,Events=events
                        };
                        lock(gate)
                        {
                            outcomes[i]=outcome;
                            Monitor.PulseAll(gate);
                        }
                    }
                }
                finally
                {
                    lock(gate)
                    {
                        workersDone++;
                        Monitor.PulseAll(gate);
                    }
                }
            });
        }

        int code=0;
        for(int emit=0;emit<count;emit++)
        {
            JobOutcome o;
            lock(gate)
            {
                while(outcomes[emit]==null && workersDone<workerCount)
                    Monitor.Wait(gate);
                o=outcomes[emit];
                outcomes[emit]=null;
            }
            if(o==null)continue;
            progress?.Report((emit+1)+"/"+count+" "+o.Current);
            if(o.Events!=null)
            {
                foreach(var e in o.Events)
                {
                    if(suggestTokens!=null && e.Type!=DegradationEventType.Converted)suggestTokens.Add(e.Source);
                    if(a.Has("pdf"))report.AddDetail(o.Current,e);
                    if(a.IsDetailed){log?.Detail(o.Current,e);table?.Detail(o.Current,e);}
                    if(verbose && shown<500)
                    {
                        shown++;
                        error.WriteLine(e.Line+"行 "+e.Column+"列 "+Runner.Display(e.Source)+" → "+
                            Runner.Display(e.Output)+" "+e.Type+" "+e.Reason);
                    }
                }
            }
            if(!o.Success)
            {
                code=7;
                error.WriteLine(o.Current+" "+o.Result+" "+o.FailureMessage);
            }
            else if(code==0 && ((o.Stats.Replaced+o.Stats.Removed>0 && !a.IsWarningsAsSuccess) || (failOnChanges && o.Stats.Converted+o.Stats.Replaced+o.Stats.Removed>0)))
            {
                code=1;
            }
            report.Files.Add(new ReportFile{Path=o.Current,Success=o.Success,Statistics=o.Stats,Result=o.Result,Elapsed=o.Elapsed});
            jsonEntries?.Add(new SummaryJson.FileEntry{Path=o.Current,Destination=o.Destination,Result=o.Result,Success=o.Success,ElapsedMs=(long)o.Elapsed.TotalMilliseconds,Statistics=o.Stats});
            foreach(var writer in new[]{log,table})
                writer?.Summary(Runner.Runtime,Runner.Version,report.Conditions,map,o.Current,o.Destination,o.Bytes,o.Elapsed,o.Result,o.Stats);
            if(!a.IsQuiet)error.WriteLine(o.Current+" "+o.Result+" 入力 "+o.Stats.Tokens+" 無変換 "+o.Stats.Unchanged+" 適用 "+o.Stats.Mapped+
                " 縮退 "+o.Stats.Converted+" 代替 "+o.Stats.Replaced+" 削除 "+o.Stats.Removed);
        }

        Task.WaitAll(workers);
        if(fatal!=null)ExceptionDispatchInfo.Capture(fatal).Throw();
        cancel.ThrowIfCancellationRequested();
        return code;
    }

    private void WriteSuggestMapCsv()
    {
        using var csvFile=new AtomicFile(a.Get("suggest-map-csv"));
        using(var writer=new StreamWriter(csvFile.Stream,new System.Text.UTF8Encoding(false),4096,leaveOpen:true))
        {
            writer.Write("source,target\r\n");
            bool excelSafe=a.IsExcelSafe;
            foreach(string token in suggestTokens.OrderBy(x=>x,StringComparer.Ordinal))
            {
                writer.Write(CsvCell(token,excelSafe));
                writer.Write(",\r\n");
            }
            writer.Flush();
        }
        csvFile.Commit(cancel);
    }

    private static string CsvCell(string value,bool excelSafe)
    {
        string s=value??"";
        if(excelSafe && s.Length>0 && (s[0]=='='||s[0]=='+'||s[0]=='-'||s[0]=='@'||s[0]=='\t'||s[0]=='\r'))
            s="'"+s;
        if(s.IndexOfAny(new[]{',','"','\r','\n'})>=0)
            return "\""+s.Replace("\"","\"\"")+"\"";
        return s;
    }

    static Stream Open(string path)
    {
        try{return File.OpenRead(path);}
        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
        {throw new ConversionException(4,"入力を開けません",-1,e);}
    }
}
