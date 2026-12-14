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
    readonly StreamWriter writer;
    readonly bool csv,safe;
    readonly StringBuilder lineBuffer=new StringBuilder(256);
    readonly Dictionary<string,string> pointsCache=new Dictionary<string,string>(StringComparer.Ordinal);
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
        if(pointsCache.Count<4096)pointsCache[value]=computed;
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
        sb.Append(value.ToString(CultureInfo.InvariantCulture));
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
        sb.Append(name).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));
    }

    void WriteLineBuffer()
    {
#if NET10_0_OR_GREATER
        writer.WriteLine(lineBuffer);
#else
        writer.WriteLine(lineBuffer.ToString());
#endif
    }

    /// <summary>入力中の1位置。最終成否は後続の Summary を参照。</summary>
    public void Detail(string input,DegradationEvent e)
    {
        var sb=lineBuffer;
        sb.Clear();
        string srcCode=CachedPoints(e.Source);
        string mapCode=CachedPoints(e.MappedTo);
        string outCode=CachedPoints(e.Output);
        string type=TypeName(e.Type);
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
            AppendCsvString(sb,e.Source); sb.Append(',');
            AppendCsvString(sb,srcCode); sb.Append(',');
            AppendCsvString(sb,e.MappedTo); sb.Append(',');
            AppendCsvString(sb,mapCode); sb.Append(',');
            AppendCsvString(sb,e.Output); sb.Append(',');
            AppendCsvString(sb,outCode); sb.Append(',');
            AppendCsvString(sb,type); sb.Append(',');
            AppendCsvString(sb,e.Reason); sb.Append(",\"1\"");
            WriteLineBuffer();
            return;
        }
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
