using System;
using System.Collections.Generic;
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
        internal byte B0, B1, B2, B3;
        internal int ByteLen;
        internal bool Prefix;
        internal bool NeedsLookahead;
        internal bool AsciiBulkSafe;
    }
    Decision Decide(int scalar,string token,DegradationOptions o,bool stringOutput)
    {
        map.Entries.TryGetValue(token,out var mapped);
        string candidate=mapped??token;
        string reason=null;
        if(o.TargetCharacterSet!=CharacterSet.Unicode && !CharacterData.AllTokensInSetOrCommon(candidate,o.TargetCharacterSet))reason="文字集合外";
        else if(o.OutputEncoding==TextEncoding.Cp932 && !TextCodec.CanEncode932(candidate))reason="CP932不可";
        string actual=reason==null?candidate:o.UnmappableAction==UnmappableCharacterAction.Replace?o.ReplacementCharacter:"";
        bool prefix=CharacterData.Prefix(token);
        bool needsLookahead=prefix||map.IsMultiScalarPrefix(scalar);
        var encoded=TextCodec.Encode(actual,stringOutput?TextEncoding.Utf8:o.OutputEncoding);
        int len=encoded.Length;
        byte b0=len>0?encoded[0]:(byte)0;
        return new Decision{
            Scalar=scalar,Source=token,Target=mapped,Actual=actual,Reason=reason,
            Prefix=prefix,NeedsLookahead=needsLookahead,
            AsciiBulkSafe=scalar>=0 && scalar<128 && scalar!=10 && scalar!=13 && mapped==null && reason==null && !needsLookahead && len==1 && b0==scalar,
            Bytes=encoded,ByteLen=len,
            B0=b0,
            B1=len>1?encoded[1]:(byte)0,
            B2=len>2?encoded[2]:(byte)0,
            B3=len>3?encoded[3]:(byte)0
        };
    }
    static string Scalar(int scalar)
    {
#if NET10_0_OR_GREATER
        return new Rune(scalar).ToString();
#else
        return char.ConvertFromUtf32(scalar);
#endif
    }
    static bool IsVariationSelector(int scalar)
        => (scalar >= 0xFE00 && scalar <= 0xFE0F) || (scalar >= 0xE0100 && scalar <= 0xE01EF);
    static bool MayStartVariationSelector(byte[] buf, int idx, int end)
    {
        byte b0 = buf[idx];
        if (b0 == 0xEF) return idx + 1 >= end || buf[idx + 1] == 0xB8;
        if (b0 == 0xF3) return idx + 1 >= end || buf[idx + 1] == 0xA0;
        return false;
    }

#if NET10_0_OR_GREATER
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
#endif
    void RunFastNoDetail(ScalarReader reader,Stream output,byte[] outBuf,ref int used,
        Decision[] cache,DegradationOptions o,bool stringOutput,
        DegradationStatistics s,ref long offset,ref long line,ref long column,ref bool cr)
    {
        byte[] inBuf=reader.Buffer;
        int inIdx=reader.Index;
        int inEnd=reader.Count;
        int startInIdx=inIdx;
        long basePos=reader.Position;
        bool isCp932=reader.IsCp932;
        bool rejectBom=reader.RejectBom;
        bool multiOnlyVs=map.MultiScalarSecondIsOnlyVariationSelector;
        bool abortUnmappable=o.UnmappableAction==UnmappableCharacterAction.Abort;
        bool replaceUnmappable=o.UnmappableAction==UnmappableCharacterAction.Replace;
        int outLen=outBuf.Length;
        long locTokens=0,locScalars=0,locMapped=0,locUnchanged=0,locConverted=0,locReplaced=0,locRemoved=0;

        while(inIdx<inEnd && locTokens<16384)
        {
            int b=inBuf[inIdx];
            if(b<128)
            {
                var d=cache[b];
                if(d==null || d.Scalar!=b)d=cache[b]=Decide(b,Scalar(b),o,stringOutput);
                if(d.AsciiBulkSafe)
                {
                    int runStart=inIdx;
                    int maxCopy=outLen-used;
                    if(maxCopy==0)
                    {
                        output.Write(outBuf,0,used);
                        used=0;
                        maxCopy=outLen;
                    }
                    int remTokens=(int)(16384-locTokens);
                    int limit=inIdx+maxCopy;
                    if(limit>inEnd)limit=inEnd;
                    if(limit-inIdx>remTokens)limit=inIdx+remTokens;
                    inIdx++;
                    while(inIdx<limit)
                    {
                        int nb=inBuf[inIdx];
                        if(nb>=128)break;
                        var nd=cache[nb];
                        if(nd==null || nd.Scalar!=nb || !nd.AsciiBulkSafe)break;
                        inIdx++;
                    }
                    if(!isCp932 && inIdx>runStart && (inIdx>=inEnd || MayStartVariationSelector(inBuf,inIdx,inEnd)))
                        inIdx--;
                    int run=inIdx-runStart;
                    if(run==0)break;
                    if(run==1)outBuf[used++]=(byte)b;
                    else
                    {
                        Buffer.BlockCopy(inBuf,runStart,outBuf,used,run);
                        used+=run;
                    }
                    locTokens+=run;
                    locScalars+=run;
                    locUnchanged+=run;
                    offset+=run;
                    column+=run;
                    cr=false;
                    continue;
                }
                if((b==10 || b==13) && d.Target==null && d.Reason==null && !d.NeedsLookahead && d.ByteLen==1 && d.B0==b)
                {
                    if(used>=outLen){output.Write(outBuf,0,used);used=0;}
                    outBuf[used++]=(byte)b;
                    inIdx++;
                    locTokens++;
                    locScalars++;
                    locUnchanged++;
                    offset++;
                    if(b==13 || !cr)line++;
                    column=1;
                    cr=b==13;
                    continue;
                }
                if(d.NeedsLookahead || (d.Reason!=null && abortUnmappable))break;
                if(!isCp932 && b!=10 && b!=13 && (inIdx+1>=inEnd || MayStartVariationSelector(inBuf,inIdx+1,inEnd)))break;
                locTokens++;
                locScalars++;
                if(d.Target!=null)locMapped++;
                if(d.Reason==null)
                {
                    if(d.Target==null)locUnchanged++;
                    else locConverted++;
                }
                else if(replaceUnmappable)locReplaced++;
                else locRemoved++;
                int ablen=d.ByteLen;
                if(used+ablen>outLen){output.Write(outBuf,0,used);used=0;}
                if(ablen==1)outBuf[used]=d.B0;
                else if(ablen==2){outBuf[used]=d.B0;outBuf[used+1]=d.B1;}
                else if(ablen==3){outBuf[used]=d.B0;outBuf[used+1]=d.B1;outBuf[used+2]=d.B2;}
                else if(ablen==4){outBuf[used]=d.B0;outBuf[used+1]=d.B1;outBuf[used+2]=d.B2;outBuf[used+3]=d.B3;}
                else if(ablen>0)Buffer.BlockCopy(d.Bytes,0,outBuf,used,ablen);
                used+=ablen;
                inIdx++;
                offset++;
                if(b==13 || b==10){if(b==13 || !cr)line++;column=1;cr=b==13;}
                else{column++;cr=false;}
                continue;
            }

            int v,byteStep,utf16Step;
            if(isCp932)
            {
                if((b>=0x81 && b<=0x9f) || (b>=0xe0 && b<=0xfc))
                {
                    if(inEnd-inIdx<2)break;
                    v=CharacterData.Decode932((b<<8)|inBuf[inIdx+1]);
                    if(v<0)break;
                    byteStep=2;
                    utf16Step=1;
                }
                else
                {
                    v=CharacterData.Decode932(b);
                    if(v<0)break;
                    byteStep=1;
                    utf16Step=1;
                }
            }
            else
            {
                if(b>=0xe1 && b<=0xef && b!=0xed)
                {
                    if(inEnd-inIdx<3)break;
                    if(b==0xef && rejectBom && basePos+(inIdx-startInIdx)==0)break;
                    int b1=inBuf[inIdx+1],b2=inBuf[inIdx+2];
                    if((b1&0xc0)!=0x80 || (b2&0xc0)!=0x80)break;
                    v=((b&15)<<12)|((b1&63)<<6)|(b2&63);
                    byteStep=3;
                    utf16Step=1;
                }
                else if(b>=0xf0 && b<=0xf4)
                {
                    if(inEnd-inIdx<4)break;
                    int b1=inBuf[inIdx+1],b2=inBuf[inIdx+2],b3=inBuf[inIdx+3];
                    if((b1&0xc0)!=0x80 || (b2&0xc0)!=0x80 || (b3&0xc0)!=0x80)break;
                    v=((b&7)<<18)|((b1&63)<<12)|((b2&63)<<6)|(b3&63);
                    if(v<0x10000 || v>0x10ffff)break;
                    byteStep=4;
                    utf16Step=2;
                }
                else if(b>=0xc2 && b<=0xdf)
                {
                    if(inEnd-inIdx<2)break;
                    int b1=inBuf[inIdx+1];
                    if((b1&0xc0)!=0x80)break;
                    v=((b&31)<<6)|(b1&63);
                    byteStep=2;
                    utf16Step=1;
                }
                else break;
            }

            int slot=v&8191;
            var dec=cache[slot];
            if(dec==null || dec.Scalar!=v)dec=cache[slot]=Decide(v,Scalar(v),o,stringOutput);
            if((dec.NeedsLookahead && (dec.Prefix || !multiOnlyVs)) || (dec.Reason!=null && abortUnmappable))break;
            if(!isCp932 && !IsVariationSelector(v))
            {
                int nextIdx=inIdx+byteStep;
                if(nextIdx>=inEnd || MayStartVariationSelector(inBuf,nextIdx,inEnd))break;
            }

            locTokens++;
            locScalars++;
            if(dec.Target!=null)locMapped++;
            if(dec.Reason==null)
            {
                if(dec.Target==null)locUnchanged++;
                else locConverted++;
            }
            else if(replaceUnmappable)locReplaced++;
            else locRemoved++;

            int blen=dec.ByteLen;
            if(used+blen>outLen){output.Write(outBuf,0,used);used=0;}
            if(blen==3){outBuf[used]=dec.B0;outBuf[used+1]=dec.B1;outBuf[used+2]=dec.B2;}
            else if(blen==2){outBuf[used]=dec.B0;outBuf[used+1]=dec.B1;}
            else if(blen==1){outBuf[used]=dec.B0;}
            else if(blen==4){outBuf[used]=dec.B0;outBuf[used+1]=dec.B1;outBuf[used+2]=dec.B2;outBuf[used+3]=dec.B3;}
            else if(blen>0){Buffer.BlockCopy(dec.Bytes,0,outBuf,used,blen);}
            used+=blen;
            inIdx+=byteStep;
            offset+=utf16Step;
            column++;
            cr=false;
        }

        if(inIdx!=startInIdx)
        {
            reader.CommitFast(inIdx);
            s.Tokens+=locTokens;
            s.Scalars+=locScalars;
            s.Mapped+=locMapped;
            s.Unchanged+=locUnchanged;
            s.Converted+=locConverted;
            s.Replaced+=locReplaced;
            s.Removed+=locRemoved;
        }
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
        var pairs=new Dictionary<long,Decision>();
#if NET10_0_OR_GREATER
        var buffer=ArrayPool<byte>.Shared.Rent(65536);
#else
        var buffer=new byte[65536];
#endif
        try
        {
            using var reader=new ScalarReader(input,encoding,o.BufferSize,stringInput);
            if(!stringOutput && o.OutputEncoding==TextEncoding.Utf8Bom)output.Write(TextCodec.Bom,0,3);
            int used=0;
            long offset=0,line=1,column=1;
            bool cr=false;

            if(map.MaxSourceScalars<=1)
            {
                bool hasNext=false;
                int nextScalar=0;
                long nextStart=0;
                while(true)
                {
                    if(detail==null && !hasNext)
                    {
                        while(reader.EnsureBuffer())
                        {
                            int before=reader.Index;
                            RunFastNoDetail(reader,output,buffer,ref used,cache,o,stringOutput,s,ref offset,ref line,ref column,ref cr);
                            if(reader.Index==before)break;
                            cancel.ThrowIfCancellationRequested();
                            progress?.Report(reader.Position);
                        }
                    }
                    long start;
                    int v;
                    if(hasNext)
                    {
                        hasNext=false;
                        start=nextStart;
                        v=nextScalar;
                    }
                    else
                    {
                        start=reader.Position;
                        v=reader.Next();
                        if(v<0)break;
                    }
                    if((s.Tokens&16383)==0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        progress?.Report(reader.Position);
                    }
                    int slot=v&8191;
                    var d=cache[slot];
                    if(d==null || d.Scalar!=v)d=cache[slot]=Decide(v,Scalar(v),o,stringOutput);
                    int consumed=1;

                    bool checkVs=!IsVariationSelector(v) && v!=10 && v!=13;
                    if(d.Prefix || checkVs)
                    {
                        nextStart=reader.Position;
                        nextScalar=reader.Next();
                        if(nextScalar>=0)
                        {
                            if(d.Prefix)
                            {
                                long key=((long)v<<21)+nextScalar;
                                if(!pairs.TryGetValue(key,out var pair))
                                {
                                    string token=d.Source+Scalar(nextScalar);
                                    if(CharacterData.Composite(token))pair=Decide(v,token,o,stringOutput);
                                    if(pairs.Count<1024)pairs.Add(key,pair);
                                }
                                if(pair!=null){d=pair;consumed=2;}
                            }
                            if(consumed==1 && checkVs && IsVariationSelector(nextScalar))
                            {
                                long key=((long)v<<21)+nextScalar;
                                if(!pairs.TryGetValue(key,out var pair) || pair==null)
                                {
                                    pair=Decide(v,d.Source+Scalar(nextScalar),o,stringOutput);
                                    if(pairs.Count<1024)pairs[key]=pair;
                                }
                                d=pair;
                                consumed=2;
                            }
                            if(consumed==1) hasNext=true;
                        }
                    }

                    s.Tokens++;
                    s.Scalars+=consumed;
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
                    int blen=d.ByteLen;
                    if(used+blen>buffer.Length){output.Write(buffer,0,used);used=0;}
                    if(blen==3){buffer[used]=d.B0;buffer[used+1]=d.B1;buffer[used+2]=d.B2;}
                    else if(blen==2){buffer[used]=d.B0;buffer[used+1]=d.B1;}
                    else if(blen==1){buffer[used]=d.B0;}
                    else if(blen==4){buffer[used]=d.B0;buffer[used+1]=d.B1;buffer[used+2]=d.B2;buffer[used+3]=d.B3;}
                    else if(blen>0){Buffer.BlockCopy(d.Bytes,0,buffer,used,blen);}
                    used+=blen;
                    offset+=d.Source.Length;
                    if(consumed==1 && (v==13||v==10)){if(v==13||!cr)line++;column=1;cr=v==13;}
                    else {column++;cr=false;}
                }
            }
            else
            {
                Dictionary<string,Decision> multiCache=null;
                int maxLookahead=Math.Max(2,map.MaxSourceScalars);
                var lookScalars=new int[maxLookahead];
                var lookStarts=new long[maxLookahead];
                int head=0,count=0;
                bool eof=false;

                bool Ensure(int needed)
                {
                    while(count<needed && !eof)
                    {
                        long pos=reader.Position;
                        int next=reader.Next();
                        if(next<0){eof=true;break;}
                        int idx=head+count;
                        if(idx>=maxLookahead)idx-=maxLookahead;
                        lookScalars[idx]=next;
                        lookStarts[idx]=pos;
                        count++;
                    }
                    return count>=needed;
                }

                while(true)
                {
                    if(detail==null && count==0 && !eof)
                    {
                        while(reader.EnsureBuffer())
                        {
                            int before=reader.Index;
                            RunFastNoDetail(reader,output,buffer,ref used,cache,o,stringOutput,s,ref offset,ref line,ref column,ref cr);
                            if(reader.Index==before)break;
                            cancel.ThrowIfCancellationRequested();
                            progress?.Report(reader.Position);
                        }
                    }
                    if(!Ensure(1))break;
                    if((s.Tokens&16383)==0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        progress?.Report(reader.Position);
                    }
                    long start=lookStarts[head];
                    int v=lookScalars[head];
                    int slot=v&8191;
                    var d=cache[slot];
                    if(d==null || d.Scalar!=v)d=cache[slot]=Decide(v,Scalar(v),o,stringOutput);
                    int consumed=1;

                    if(d.NeedsLookahead)
                    {
                        int bestLen=1;
                        string bestKey=null;
                        if(map.IsMultiScalarPrefix(v))
                        {
                            var node=map.Root;
                            for(int depth=1;depth<=map.MaxSourceScalars;depth++)
                            {
                                if(!Ensure(depth))break;
                                int idx=head+depth-1;
                                if(idx>=maxLookahead)idx-=maxLookahead;
                                int sv=lookScalars[idx];
                                if(node.Children==null || !node.Children.TryGetValue(sv,out node))break;
                                if(node.Key!=null){bestLen=depth;bestKey=node.Key;}
                            }
                        }

                        if(bestLen==2)
                        {
                            int idx1=head+1;
                            if(idx1>=maxLookahead)idx1-=maxLookahead;
                            long key=((long)v<<21)+lookScalars[idx1];
                            if(!pairs.TryGetValue(key,out var pair) || pair==null)
                            {
                                pair=Decide(v,bestKey,o,stringOutput);
                                if(pairs.Count<1024)pairs[key]=pair;
                            }
                            d=pair;
                            consumed=2;
                        }
                        else if(bestLen>=3)
                        {
                            multiCache??=new Dictionary<string,Decision>(StringComparer.Ordinal);
                            if(!multiCache.TryGetValue(bestKey,out var multi))
                            {
                                multi=Decide(v,bestKey,o,stringOutput);
                                if(multiCache.Count<1024)multiCache.Add(bestKey,multi);
                            }
                            d=multi;
                            consumed=bestLen;
                        }
                        else if(d.Prefix && Ensure(2))
                        {
                            int idx1=head+1;
                            if(idx1>=maxLookahead)idx1-=maxLookahead;
                            int v1=lookScalars[idx1];
                            long key=((long)v<<21)+v1;
                            if(!pairs.TryGetValue(key,out var pair))
                            {
                                string token=d.Source+Scalar(v1);
                                if(CharacterData.Composite(token))pair=Decide(v,token,o,stringOutput);
                                if(pairs.Count<1024)pairs.Add(key,pair);
                            }
                            if(pair!=null){d=pair;consumed=2;}
                        }
                    }

                    if(consumed==1 && !IsVariationSelector(v) && v!=10 && v!=13 && Ensure(2))
                    {
                        int idx1=head+1;
                        if(idx1>=maxLookahead)idx1-=maxLookahead;
                        int v1=lookScalars[idx1];
                        if(IsVariationSelector(v1))
                        {
                            long key=((long)v<<21)+v1;
                            if(!pairs.TryGetValue(key,out var pair) || pair==null)
                            {
                                pair=Decide(v,d.Source+Scalar(v1),o,stringOutput);
                                if(pairs.Count<1024)pairs[key]=pair;
                            }
                            d=pair;
                            consumed=2;
                        }
                    }

                    head+=consumed;
                    if(head>=maxLookahead)head-=maxLookahead;
                    count-=consumed;

                    s.Tokens++;
                    s.Scalars+=consumed;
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
                    int blen=d.ByteLen;
                    if(used+blen>buffer.Length){output.Write(buffer,0,used);used=0;}
                    if(blen==3){buffer[used]=d.B0;buffer[used+1]=d.B1;buffer[used+2]=d.B2;}
                    else if(blen==2){buffer[used]=d.B0;buffer[used+1]=d.B1;}
                    else if(blen==1){buffer[used]=d.B0;}
                    else if(blen==4){buffer[used]=d.B0;buffer[used+1]=d.B1;buffer[used+2]=d.B2;buffer[used+3]=d.B3;}
                    else if(blen>0){Buffer.BlockCopy(d.Bytes,0,buffer,used,blen);}
                    used+=blen;
                    offset+=d.Source.Length;
                    if(consumed==1 && (v==13||v==10)){if(v==13||!cr)line++;column=1;cr=v==13;}
                    else {column++;cr=false;}
                }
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
