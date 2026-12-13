using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using static JisDegradation.Core.CharacterSetValidator;

namespace JisDegradation.Core;

/// <summary>処理中に明細を逐次書き込む。1ライターを並行利用しないこと。</summary>
public sealed class ConversionLog : IDisposable
{
    const string Columns="Kind,Time,Runtime,Version,Conditions,Map,Hash,CharsetVersion,Input,Output,Bytes,ElapsedMs,Result,Tokens,Scalars,Unchanged,Mapped,Converted,Replaced,Removed,Errors,Line,Column,Offset,ByteOffset,Source,SourceCode,MappedTo,MappedCode,Actual,ActualCode,Type,Reason,Count";
    readonly StreamWriter writer;
    readonly bool csv,safe;
    /// <summary>ストリームの所有権は呼出元に残す。</summary>
    public ConversionLog(Stream output,bool csv,bool excelSafe=false)
    {
        this.csv=csv; safe=excelSafe;
        writer=new StreamWriter(output,new UTF8Encoding(true,true),65536,true);
        writer.NewLine="\r\n";
        if(csv)writer.WriteLine(Columns);
    }
    string Escape(object value)
    {
        string s=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
        if(!csv)return s.Replace("\\","\\\\").Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t");
        if(safe && s.Length>0 && ("=+-@\r\n\t＝＋－＠".IndexOf(s[0])>=0 || char.IsWhiteSpace(s[0])))s="'"+s;
        return "\""+s.Replace("\"","\"\"")+"\"";
    }
    void Row(object[] cells)
    {
        if(csv)writer.WriteLine(string.Join(",",cells.Select(Escape)));
        else writer.WriteLine(string.Join("  ",Columns.Split(',').Zip(cells,(n,v)=>v==null?null:n+"="+Escape(v)).Where(x=>x!=null)));
    }
    /// <summary>入力中の1位置。最終成否は後続の Summary を参照。</summary>
    public void Detail(string input,DegradationEvent e)
    {
        var row=new object[34];
        row[0]="Detail"; row[8]=input;
        new object[]{e.Line,e.Column,e.Offset,e.ByteOffset,e.Source,Points(e.Source),e.MappedTo,Points(e.MappedTo),
            e.Output,Points(e.Output),e.Type,e.Reason,1}.CopyTo(row,21);
        Row(row);
    }
    /// <summary>入力ごとの確定または失敗を追記する。</summary>
    public void Summary(string runtime,string version,string conditions,DegradationMap map,string input,string output,
        long bytes,TimeSpan elapsed,string result,DegradationStatistics s)
    {
        var row=new object[34];
        new object[]{"Summary",DateTimeOffset.UtcNow.ToString("O"),runtime,version,conditions,map.Version,map.Sha256,
            CharacterData.Version,input,output,bytes,(long)elapsed.TotalMilliseconds,result,s.Tokens,s.Scalars,s.Unchanged,
            s.Mapped,s.Converted,s.Replaced,s.Removed,s.Errors}.CopyTo(row,0);
        Row(row);
    }
    /// <summary>バッファを出力してライターを解放。</summary>
    public void Dispose()=>writer.Dispose();
}
