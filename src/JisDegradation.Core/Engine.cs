using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
#if NET10_0_OR_GREATER
using System.Buffers;
using System.Text;
#endif

namespace JisDegradation.Core;

/// <summary>状態は呼出ごとに分離する。複数スレッドで再利用可能。</summary>
public sealed class DegradationEngine
{
    private readonly DegradationMap map;
    /// <summary>利用する一つのマップを指定。</summary>
    public DegradationEngine(DegradationMap map) => this.map=map??throw new ArgumentNullException(nameof(map));

    /// <summary>文字列変換。本文の U+FEFF を保持する。</summary>
    public DegradationResult Convert(string input,DegradationOptions options,Action<DegradationEvent> detail=null,CancellationToken cancel=default)
    {
        using var source=TextCodec.StringInput(input);
        using var output=new MemoryStream();
        var stats=Process(source,output,TextEncoding.Utf8,options,detail,cancel,null,null,true,true);
        return new DegradationResult{ OutputText=TextCodec.Utf8.GetString(output.ToArray()), Statistics=stats };
    }

    /// <summary>ストリームを閉じない。失敗時の部分出力は呼出元で破棄する。進捗は入力バイト数。</summary>
    public DegradationStatistics Convert(Stream input,Stream output,TextEncoding encoding,DegradationOptions options,
        Action<DegradationEvent> detail=null,CancellationToken cancel=default,IProgress<long> progress=null,
        DegradationStatistics statistics=null)
        =>Process(input,output,encoding,options,detail,cancel,progress,statistics,false,false);

    /// <summary>メモリ文字列からファイル形式で出力。</summary>
    public DegradationStatistics WriteText(string text,Stream output,DegradationOptions options,
        Action<DegradationEvent> detail=null,CancellationToken cancel=default,DegradationStatistics statistics=null)
    {
        using var source=TextCodec.StringInput(text);
        return Process(source,output,TextEncoding.Utf8,options,detail,cancel,null,statistics,true,false);
    }
    /// <summary>スレッドプールでストリーム変換を実行する。</summary>
    public Task<DegradationStatistics> ConvertAsync(Stream input,Stream output,TextEncoding encoding,DegradationOptions options,
        Action<DegradationEvent> detail=null,CancellationToken cancel=default,IProgress<long> progress=null)
        => Task.Run(()=>Convert(input,output,encoding,options,detail,cancel,progress),cancel);

    sealed class Decision
    {
        internal int Scalar;
        internal string Source, Target, Actual, Reason;
        internal byte[] Bytes;
        internal bool Prefix;
    }
    Decision Decide(int scalar,string token,DegradationOptions o,bool stringOutput)
    {
        map.Entries.TryGetValue(token,out var mapped);
        string candidate=mapped??token;
        string reason=null;
        if(!CharacterData.Common(candidate)&&!CharacterData.Contains(o.TargetCharacterSet,candidate))reason="文字集合外";
        else if(o.OutputEncoding==TextEncoding.Cp932&&!TextCodec.CanEncode932(candidate))reason="CP932不可";
        string actual=reason==null?candidate:o.UnmappableAction==UnmappableCharacterAction.Replace?o.ReplacementCharacter:"";
        return new Decision{Scalar=scalar,Source=token,Target=mapped,Actual=actual,Reason=reason,
            Prefix=CharacterData.Prefix(token),Bytes=TextCodec.Encode(actual,stringOutput?TextEncoding.Utf8:o.OutputEncoding)};
    }
    static string Scalar(int scalar)
    {
#if NET10_0_OR_GREATER
        return new Rune(scalar).ToString();
#else
        return char.ConvertFromUtf32(scalar);
#endif
    }
#if NET10_0_OR_GREATER
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
#endif
    DegradationStatistics Process(Stream input,Stream output,TextEncoding encoding,DegradationOptions o,
        Action<DegradationEvent> detail,CancellationToken cancel,IProgress<long> progress,DegradationStatistics statistics,
        bool stringInput,bool stringOutput)
    {
        o.Validate();
        if(!Enum.IsDefined(typeof(TextEncoding),encoding))throw new ArgumentException("入力符号化");
        cancel.ThrowIfCancellationRequested();
        var s=statistics??new DegradationStatistics();
        var cache=new Decision[8192];
        var pairs=new System.Collections.Generic.Dictionary<long,Decision>();
#if NET10_0_OR_GREATER
        var buffer=ArrayPool<byte>.Shared.Rent(65536);
#else
        var buffer=new byte[65536];
#endif
        try
        {
            using var reader=new ScalarReader(input,encoding,o.BufferSize,stringInput);
            if(!stringOutput && o.OutputEncoding==TextEncoding.Utf8Bom)output.Write(TextCodec.Bom,0,3);
            int used=0,pending=-1;
            long offset=0,line=1,column=1,pendingStart=0;
            bool cr=false;
            while(true)
            {
                if((s.Tokens&16383)==0)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Report(reader.Position);
                }
                long start=pending<0?reader.Position:pendingStart;
                int v=pending<0?reader.Next():pending;
                pending=-1;
                if(v<0)break;
                int slot=v&8191;
                var d=cache[slot];
                if(d==null || d.Scalar!=v)d=cache[slot]=Decide(v,Scalar(v),o,stringOutput);
                if(d.Prefix)
                {
                    pendingStart=reader.Position;
                    pending=reader.Next();
                    if(pending>=0)
                    {
                        long key=((long)v<<21)+pending;
                        if(!pairs.TryGetValue(key,out var pair))
                        {
                            string token=d.Source+Scalar(pending);
                            if(CharacterData.Composite(token))pair=Decide(v,token,o,stringOutput);
                            if(pairs.Count<1024)pairs.Add(key,pair);
                        }
                        if(pair!=null){ d=pair;pending=-1;s.Scalars++; }
                    }
                }
                s.Tokens++;s.Scalars++;
                if(d.Target!=null)s.Mapped++;
                if(d.Reason==null&&d.Target==null)s.Unchanged++;
                else
                {
                    DegradationEventType type;
                    if(d.Reason==null){type=DegradationEventType.Converted;s.Converted++;}
                    else if(o.UnmappableAction==UnmappableCharacterAction.Replace){type=DegradationEventType.Replaced;s.Replaced++;}
                    else if(o.UnmappableAction==UnmappableCharacterAction.Remove){type=DegradationEventType.Removed;s.Removed++;}
                    else type=DegradationEventType.Aborted;
                    detail?.Invoke(new DegradationEvent{Source=d.Source,MappedTo=d.Target,Output=d.Actual,Reason=d.Reason??"マップ",
                        ByteOffset=stringInput?-1:start,Line=line,Column=column,Offset=offset,Type=type});
                    if(type==DegradationEventType.Aborted)
                        throw new ConversionException(5,d.Reason+" 行 "+line+" 列 "+column+" UTF-16 "+offset,offset);
                }
                if(used+d.Bytes.Length>buffer.Length){output.Write(buffer,0,used);used=0;}
#if NET10_0_OR_GREATER
                // Avoid a variable-sized memory copy for common short tokens.
                var encoded=d.Bytes;
                if(encoded.Length==3)
                {
                    buffer[used]=encoded[0];
                    buffer[used+1]=encoded[1];
                    buffer[used+2]=encoded[2];
                }
                else if(encoded.Length==1)buffer[used]=encoded[0];
                else encoded.AsSpan().CopyTo(buffer.AsSpan(used));
#else
                for(int i=0;i<d.Bytes.Length;i++)buffer[used+i]=d.Bytes[i];
#endif
                used+=d.Bytes.Length;
                offset+=d.Source.Length;
                if(v==13||v==10){if(v==13||!cr)line++;column=1;}else column++;
                cr=v==13;
            }
            cancel.ThrowIfCancellationRequested();
            if(used>0)output.Write(buffer,0,used);
            progress?.Report(reader.Position);
            return s;
        }
        catch { s.Errors++;throw; }
        finally
        {
#if NET10_0_OR_GREATER
            ArrayPool<byte>.Shared.Return(buffer,true);
#endif
        }
    }
}
