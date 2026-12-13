using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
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
    readonly bool dry,anonymous,verbose;
    int shown;
    string current;
    public Conversion(Arguments a,DegradationMap map,Stream input,Stream output,TextWriter error,CancellationToken cancel,IProgress<string> progress)
    {
        this.a=a;this.map=map;this.input=input;this.output=output;this.error=error;this.cancel=cancel;this.progress=progress;
        engine=new DegradationEngine(map);
        options=a.Options();
        options.Validate();
        encoding=Arguments.EncodingOf(a.Get("input-encoding","utf8"));
        dry=a.Has("dry-run");anonymous=a.Has("anonymous");verbose=a.Has("verbose");
        int limit=int.Parse(a.Get("pdf-limit","500"),System.Globalization.CultureInfo.InvariantCulture);
        if(limit<0 || limit>100000)throw new ArgumentException("PDF明細上限 0..100000");
        report=new Report{DetailLimit=limit,Version=Runner.Version,Runtime=Runner.Runtime,CharsetVersion=CharacterData.Version,
            Map=map.Version,MapHash=map.Sha256,Conditions=(a.Command=="convert-text"?"Text":encoding.ToString())+" → "+
                options.OutputEncoding+" / "+options.TargetCharacterSet+" / "+options.UnmappableAction+
                (options.UnmappableAction==UnmappableCharacterAction.Replace?" "+CharacterSetValidator.Points(options.ReplacementCharacter):"")+
                (dry?" / Dry Run":"")};
        reserved=new[]{a.ArgumentFile,a.Get("map")=="builtin"?null:a.Get("map"),a.Get("log"),a.Get("csv-log"),a.Get("pdf")}
            .Where(x=>x!=null).Select(BatchPlanner.Safe).ToArray();
        if(reserved.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=reserved.Length)throw new ArgumentException("予約パス重複");
    }

    public void Report(long value)=>progress?.Report(current+"  "+value+" bytes");

    public int Run()
    {
        var files=a.All("input");
        string folder=a.Get("input-dir");
        bool text=a.Command=="convert-text";
        if(text)a.Need("text");
        string target=a.Get("output",a.Has("output-dir")||a.Has("overwrite")?null:"-");
        bool stdin=folder==null&&(files.Length==0||files.Contains("-"));
        bool stdout=target=="-";
        bool simple=stdin||stdout;
        if((files.Contains("-") && (files.Length!=1 || folder!=null)) ||
            (simple && (files.Length>1||folder!=null||a.Has("output-dir")||a.Has("overwrite")))||
            (folder==null&&(a.Has("recursive")||a.Has("pattern")||a.Has("exclude")||a.Has("flatten")))||
            (a.Has("output-dir")&&a.Has("output")))throw new ArgumentException("入出力の指定が不正です");
        var policy=a.Get("collision","fail") switch
        {
            "fail"=>CollisionPolicy.Fail,"skip"=>CollisionPolicy.Skip,"replace"=>CollisionPolicy.Replace,
            _=>throw new ArgumentException("衝突方針が不正です")
        };
        bool backup=!a.Has("no-backup");
        IReadOnlyList<FileConversion> jobs=null;
        string source=stdin?(text?"<text>":"<stdin>"):folder==null?files[0]:folder;
        if(!simple)
        {
            var plan=new BatchConversionOptions{Inputs=files,InputDirectory=folder,Output=target,OutputDirectory=a.Get("output-dir"),
                Recursive=a.Has("recursive"),Flatten=a.Has("flatten"),Overwrite=a.Has("overwrite"),Backup=backup,
                Reserved=reserved,Collision=policy,Exclude=a.All("exclude")};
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
            for(int i=0;i<count;i++)error.WriteLine(anonymous?"#"+(i+1):(jobs?[i].Input??source)+" → "+(jobs?[i].Output??target));
            error.WriteLine(count+"件");
            return 0;
        }
        using var txt=a.Has("log")?new AtomicFile(a.Get("log")):null;
        using var csv=a.Has("csv-log")?new AtomicFile(a.Get("csv-log")):null;
        int code=0;
        using(var log=txt==null?null:new ConversionLog(txt.Stream,false))
        using(var table=csv==null?null:new ConversionLog(csv.Stream,true,a.Has("excel-safe")))
        {
            for(int i=0;i<count;i++)
            {
                cancel.ThrowIfCancellationRequested();
                var job=jobs?[i];
                string file=job?.Input??source;
                current=anonymous?"#"+(i+1):file;
                string destination=anonymous?current:job?.Output??target;
                progress?.Report((i+1)+"/"+count+" "+current);
                var s=new DegradationStatistics();
                var watch=Stopwatch.StartNew();
                string result=dry?"DryRun":"OK";
                bool success=true;
                long bytes=-1;
                void Event(DegradationEvent e)
                {
                    if(a.Has("pdf"))report.AddDetail(current,e);
                    if(a.Has("details")){log?.Detail(current,e);table?.Detail(current,e);}
                    if(verbose && shown<500)
                    {
                        shown++;
                        error.WriteLine(e.Line+"行 "+e.Column+"列 "+Runner.Display(e.Source)+" → "+
                            Runner.Display(e.Output)+" "+e.Type+" "+e.Reason);
                    }
                }
                Action<DegradationEvent> detail=verbose||a.Has("pdf")||a.Has("details")?Event:null;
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
                        using var spool=!dry && stdout?new FileStream(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")),
                            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose):null;
                        Stream dest=save?.Stream??spool??Stream.Null;
                        if(text)engine.WriteText(a.Need("text"),dest,options,detail,cancel,s);
                        else engine.Convert(data??input,dest,encoding,options,detail,cancel,this,s);
                        save?.Commit(cancel);
                        if(spool!=null)
                        {
                            spool.Position=0;
                            byte[] block=new byte[65536];
                            int n;
                            while((n=spool.Read(block,0,block.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(block,0,n);}
                            output.Flush();
                        }
                    }
                    if(code==0 && s.Replaced+s.Removed>0 && !a.Has("warnings-as-success"))code=1;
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
                foreach(var writer in new[]{log,table})
                    writer?.Summary(Runner.Runtime,Runner.Version,report.Conditions,map,current,destination,bytes,watch.Elapsed,result,s);
                if(!a.Has("quiet"))error.WriteLine(current+" "+result+" 入力 "+s.Tokens+" 無変換 "+s.Unchanged+" 適用 "+s.Mapped+
                    " 縮退 "+s.Converted+" 代替 "+s.Replaced+" 削除 "+s.Removed);
                if(!success&&!a.Has("continue-on-error"))break;
            }
        }
        txt?.Commit(cancel);csv?.Commit(cancel);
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
        return code;
    }
    static Stream Open(string path)
    {
        try{return File.OpenRead(path);}
        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
        {throw new ConversionException(4,"入力を開けません",-1,e);}
    }
}
