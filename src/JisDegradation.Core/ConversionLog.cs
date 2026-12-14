using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using static JisDegradation.Core.CharacterSetValidator;

namespace JisDegradation.Core;

/// <summary>処理中に明細を逐次書き込む。1ライターを並行利用しないこと。</summary>
public sealed class ConversionLog : IDisposable
{
    const string Columns="Kind,Time,Runtime,Version,Conditions,Map,Hash,CharsetVersion,Input,Output,Bytes,ElapsedMs,Result,Tokens,Scalars,Unchanged,Mapped,Converted,Replaced,Removed,Errors,Line,Column,Offset,ByteOffset,Source,SourceCode,MappedTo,MappedCode,Actual,ActualCode,Type,Reason,Count";
    static readonly string[] ColumnNames=Columns.Split(',');
    const string CsvDetailPrefix="\"Detail\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",";
    const string CsvDetailMiddle=",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",";
    const int CacheLimit=4096;

    readonly struct DetailTailKey : IEquatable<DetailTailKey>
    {
        readonly string source, mappedTo, output, reason;
        readonly DegradationEventType type;
        internal DetailTailKey(string source,string mappedTo,string output,DegradationEventType type,string reason)
        {
            this.source=source;
            this.mappedTo=mappedTo;
            this.output=output;
            this.type=type;
            this.reason=reason;
        }
        public bool Equals(DetailTailKey other) =>
            type==other.type &&
            string.Equals(source,other.source,StringComparison.Ordinal) &&
            string.Equals(mappedTo,other.mappedTo,StringComparison.Ordinal) &&
            string.Equals(output,other.output,StringComparison.Ordinal) &&
            string.Equals(reason,other.reason,StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is DetailTailKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int h=(int)type;
                h=(h*397)^(source==null?0:StringComparer.Ordinal.GetHashCode(source));
                h=(h*397)^(mappedTo==null?0:StringComparer.Ordinal.GetHashCode(mappedTo));
                h=(h*397)^(output==null?0:StringComparer.Ordinal.GetHashCode(output));
                h=(h*397)^(reason==null?0:StringComparer.Ordinal.GetHashCode(reason));
                return h;
            }
        }
    }

    readonly StreamWriter writer;
    readonly bool csv,safe;
    readonly StringBuilder lineBuffer=new StringBuilder(256);
    readonly StringBuilder tailBuffer=new StringBuilder(128);
    readonly char[] digits=new char[20];
#if !NET10_0_OR_GREATER
    char[] writeBuffer=new char[256];
#endif
    readonly Dictionary<string,string> pointsCache=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<DetailTailKey,string> csvTailCache=new Dictionary<DetailTailKey,string>();
    string lastInput,lastInputEscaped="\"\"";

    /// <summary>ストリームの所有権は呼出元に残す。</summary>
    public ConversionLog(Stream output,bool csv,bool excelSafe=false)
    {
        this.csv=csv; safe=excelSafe;
        writer=new StreamWriter(output,new UTF8Encoding(true,true),65536,true);
        writer.NewLine="\r\n";
        if(csv)writer.WriteLine(Columns);
    }

    string CachedPoints(string value)
    {
        if(string.IsNullOrEmpty(value))return "";
        if(pointsCache.TryGetValue(value,out var cached))return cached;
        string computed=Points(value);
        if(pointsCache.Count<CacheLimit)pointsCache[value]=computed;
        return computed;
    }

    static string TypeName(DegradationEventType type)=>type switch
    {
        DegradationEventType.Converted=>"Converted",
        DegradationEventType.Replaced=>"Replaced",
        DegradationEventType.Removed=>"Removed",
        DegradationEventType.Aborted=>"Aborted",
        _=>type.ToString()
    };

    void AppendLong(StringBuilder sb,long value)
    {
        if(value==0){sb.Append('0');return;}
        ulong u;
        if(value<0)
        {
            sb.Append('-');
            u=(ulong)(-(value+1))+1UL;
        }
        else u=(ulong)value;
        int pos=20;
        while(u!=0)
        {
            ulong q=u/10;
            digits[--pos]=(char)('0'+(int)(u-q*10));
            u=q;
        }
        sb.Append(digits,pos,20-pos);
    }

    void AppendCsvString(StringBuilder sb,string s)
    {
        sb.Append('"');
        if(!string.IsNullOrEmpty(s))
        {
            if(safe && ("=+-@\r\n\t＝＋－＠".IndexOf(s[0])>=0 || char.IsWhiteSpace(s[0])))sb.Append('\'');
            int quote=s.IndexOf('"');
            if(quote<0)sb.Append(s);
            else
            {
                int start=0;
                do
                {
                    sb.Append(s,start,quote-start+1).Append('"');
                    start=quote+1;
                    quote=s.IndexOf('"',start);
                }while(quote>=0);
                if(start<s.Length)sb.Append(s,start,s.Length-start);
            }
        }
        sb.Append('"');
    }

    void AppendCsvLong(StringBuilder sb,long value)
    {
        sb.Append('"');
        if(safe && value<0)sb.Append('\'');
        AppendLong(sb,value);
        sb.Append('"');
    }

    void AppendTxtString(StringBuilder sb,string s)
    {
        if(string.IsNullOrEmpty(s))return;
        for(int i=0;i<s.Length;i++)
        {
            char c=s[i];
            if(c=='\\')sb.Append("\\\\");
            else if(c=='\r')sb.Append("\\r");
            else if(c=='\n')sb.Append("\\n");
            else if(c=='\t')sb.Append("\\t");
            else sb.Append(c);
        }
    }

    void AppendTxtField(StringBuilder sb,string name,string value)
    {
        if(value==null)return;
        if(sb.Length>0)sb.Append("  ");
        sb.Append(name).Append('=');
        AppendTxtString(sb,value);
    }

    void AppendTxtLong(StringBuilder sb,string name,long value)
    {
        if(sb.Length>0)sb.Append("  ");
        sb.Append(name).Append('=');
        AppendLong(sb,value);
    }

    void WriteLineBuffer()
    {
#if NET10_0_OR_GREATER
        writer.WriteLine(lineBuffer);
#else
        int len=lineBuffer.Length;
        if(len>writeBuffer.Length)writeBuffer=new char[Math.Max(len,writeBuffer.Length*2)];
        lineBuffer.CopyTo(0,writeBuffer,0,len);
        writer.WriteLine(writeBuffer,0,len);
#endif
    }

    string CachedCsvTail(DegradationEvent e)
    {
        var key=new DetailTailKey(e.Source,e.MappedTo,e.Output,e.Type,e.Reason);
        if(csvTailCache.TryGetValue(key,out var cached))return cached;
        var tb=tailBuffer;
        tb.Clear();
        AppendCsvString(tb,e.Source); tb.Append(',');
        AppendCsvString(tb,CachedPoints(e.Source)); tb.Append(',');
        AppendCsvString(tb,e.MappedTo); tb.Append(',');
        AppendCsvString(tb,CachedPoints(e.MappedTo)); tb.Append(',');
        AppendCsvString(tb,e.Output); tb.Append(',');
        AppendCsvString(tb,CachedPoints(e.Output)); tb.Append(',');
        AppendCsvString(tb,TypeName(e.Type)); tb.Append(',');
        AppendCsvString(tb,e.Reason); tb.Append(",\"1\"");
        string built=tb.ToString();
        if(csvTailCache.Count<CacheLimit)csvTailCache[key]=built;
        return built;
    }

    /// <summary>入力中の1位置。最終成否は後続の Summary を参照。</summary>
    public void Detail(string input,DegradationEvent e)
    {
        var sb=lineBuffer;
        sb.Clear();
        if(csv)
        {
            if(!ReferenceEquals(input,lastInput))
            {
                var tmp=new StringBuilder();
                AppendCsvString(tmp,input);
                lastInput=input;
                lastInputEscaped=tmp.ToString();
            }
            sb.Append(CsvDetailPrefix).Append(lastInputEscaped).Append(CsvDetailMiddle);
            AppendCsvLong(sb,e.Line); sb.Append(',');
            AppendCsvLong(sb,e.Column); sb.Append(',');
            AppendCsvLong(sb,e.Offset); sb.Append(',');
            AppendCsvLong(sb,e.ByteOffset); sb.Append(',');
            sb.Append(CachedCsvTail(e));
            WriteLineBuffer();
            return;
        }
        string srcCode=CachedPoints(e.Source);
        string mapCode=CachedPoints(e.MappedTo);
        string outCode=CachedPoints(e.Output);
        string type=TypeName(e.Type);
        AppendTxtField(sb,"Kind","Detail");
        AppendTxtField(sb,"Input",input);
        AppendTxtLong(sb,"Line",e.Line);
        AppendTxtLong(sb,"Column",e.Column);
        AppendTxtLong(sb,"Offset",e.Offset);
        AppendTxtLong(sb,"ByteOffset",e.ByteOffset);
        AppendTxtField(sb,"Source",e.Source);
        AppendTxtField(sb,"SourceCode",srcCode);
        AppendTxtField(sb,"MappedTo",e.MappedTo);
        AppendTxtField(sb,"MappedCode",mapCode);
        AppendTxtField(sb,"Actual",e.Output);
        AppendTxtField(sb,"ActualCode",outCode);
        AppendTxtField(sb,"Type",type);
        AppendTxtField(sb,"Reason",e.Reason);
        AppendTxtLong(sb,"Count",1);
        WriteLineBuffer();
    }

    /// <summary>入力ごとの確定または失敗を追記する。</summary>
    public void Summary(string runtime,string version,string conditions,DegradationMap map,string input,string output,
        long bytes,TimeSpan elapsed,string result,DegradationStatistics s)
    {
        var sb=lineBuffer;
        sb.Clear();
        string time=DateTimeOffset.UtcNow.ToString("O",CultureInfo.InvariantCulture);
        long ms=(long)elapsed.TotalMilliseconds;
        if(csv)
        {
            AppendCsvString(sb,"Summary"); sb.Append(',');
            AppendCsvString(sb,time); sb.Append(',');
            AppendCsvString(sb,runtime); sb.Append(',');
            AppendCsvString(sb,version); sb.Append(',');
            AppendCsvString(sb,conditions); sb.Append(',');
            AppendCsvString(sb,map.Version); sb.Append(',');
            AppendCsvString(sb,map.Sha256); sb.Append(',');
            AppendCsvString(sb,CharacterData.Version); sb.Append(',');
            AppendCsvString(sb,input); sb.Append(',');
            AppendCsvString(sb,output); sb.Append(',');
            AppendCsvLong(sb,bytes); sb.Append(',');
            AppendCsvLong(sb,ms); sb.Append(',');
            AppendCsvString(sb,result); sb.Append(',');
            AppendCsvLong(sb,s.Tokens); sb.Append(',');
            AppendCsvLong(sb,s.Scalars); sb.Append(',');
            AppendCsvLong(sb,s.Unchanged); sb.Append(',');
            AppendCsvLong(sb,s.Mapped); sb.Append(',');
            AppendCsvLong(sb,s.Converted); sb.Append(',');
            AppendCsvLong(sb,s.Replaced); sb.Append(',');
            AppendCsvLong(sb,s.Removed); sb.Append(',');
            AppendCsvLong(sb,s.Errors);
            sb.Append(",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"");
            WriteLineBuffer();
            return;
        }
        AppendTxtField(sb,ColumnNames[0],"Summary");
        AppendTxtField(sb,ColumnNames[1],time);
        AppendTxtField(sb,ColumnNames[2],runtime);
        AppendTxtField(sb,ColumnNames[3],version);
        AppendTxtField(sb,ColumnNames[4],conditions);
        AppendTxtField(sb,ColumnNames[5],map.Version);
        AppendTxtField(sb,ColumnNames[6],map.Sha256);
        AppendTxtField(sb,ColumnNames[7],CharacterData.Version);
        AppendTxtField(sb,ColumnNames[8],input);
        AppendTxtField(sb,ColumnNames[9],output);
        AppendTxtLong(sb,ColumnNames[10],bytes);
        AppendTxtLong(sb,ColumnNames[11],ms);
        AppendTxtField(sb,ColumnNames[12],result);
        AppendTxtLong(sb,ColumnNames[13],s.Tokens);
        AppendTxtLong(sb,ColumnNames[14],s.Scalars);
        AppendTxtLong(sb,ColumnNames[15],s.Unchanged);
        AppendTxtLong(sb,ColumnNames[16],s.Mapped);
        AppendTxtLong(sb,ColumnNames[17],s.Converted);
        AppendTxtLong(sb,ColumnNames[18],s.Replaced);
        AppendTxtLong(sb,ColumnNames[19],s.Removed);
        AppendTxtLong(sb,ColumnNames[20],s.Errors);
        WriteLineBuffer();
    }

    /// <summary>バッファを出力してライターを解放。</summary>
    public void Dispose()=>writer.Dispose();
}
