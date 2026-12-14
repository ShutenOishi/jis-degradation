using System;
using System.IO;
using System.Text;
#if NET10_0_OR_GREATER
using System.Buffers;
#endif

namespace JisDegradation.Core;

/// <summary>固定対応表と例外フォールバックによる厳密な符号化。</summary>
public static class TextCodec
{
    internal static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    internal static readonly byte[] Bom={239,187,191};
    internal static bool CanEncode932(string value)
    {
        for(int i=0;i<value.Length;i++)
        {
            int scalar=char.ConvertToUtf32(value,i);
            if(CharacterData.Encode932(scalar)<0)return false;
            if(scalar>65535)i++;
        }
        return true;
    }
    internal static byte[] Encode(string text,TextEncoding encoding)
    {
        if(encoding!=TextEncoding.Cp932)return Utf8.GetBytes(text);
        var bytes=new byte[text.Length*2];
        int n=0;
        for(int i=0;i<text.Length;i++)
        {
            int scalar=char.ConvertToUtf32(text,i);
            int code=CharacterData.Encode932(scalar);
            if(code<0)throw new EncoderFallbackException("CP932 出力不可 UTF-16 位置 "+i);
            if(scalar>65535)i++;
            if(code>255) bytes[n++]=(byte)(code>>8);
            bytes[n++]=(byte)code;
        }
        Array.Resize(ref bytes,n);
        return bytes;
    }
    /// <summary>メモリに収まる本文を読む。BOM が指定と不一致の場合は失敗。</summary>
    public static string Read(Stream input,TextEncoding encoding)
    {
        if(!Enum.IsDefined(typeof(TextEncoding),encoding))throw new ArgumentOutOfRangeException(nameof(encoding));
        using var reader=new ScalarReader(input,encoding,65536);
        var builder=new StringBuilder();
        int v;
        while((v=reader.Next())>=0)
            if(v<=65535)builder.Append((char)v);else builder.Append(char.ConvertFromUtf32(v));
        return builder.ToString();
    }
    /// <summary>縮退せずに書く。表示不能文字は例外。</summary>
    public static void Write(Stream output,string text,TextEncoding encoding)
    {
        if(!Enum.IsDefined(typeof(TextEncoding),encoding))throw new ArgumentOutOfRangeException(nameof(encoding));
        var bytes=Encode(text,encoding);
        if(encoding==TextEncoding.Utf8Bom)output.Write(Bom,0,3);
        output.Write(bytes,0,bytes.Length);
    }
    internal static Stream StringInput(string text)
    {
        try { return new MemoryStream(Utf8.GetBytes(text),false); }
        catch(EncoderFallbackException ex)
        { throw new ConversionException(4,"不正なサロゲート UTF-16 位置 "+ex.Index,ex.Index,ex); }
    }
}

internal sealed class ScalarReader : IDisposable
{
    readonly Stream input;
    readonly bool cp932;
    readonly byte[] bytes;
    readonly int size;
    int index,count;
    bool rejectBom;
    internal long Position { get; private set; }
    internal byte[] Buffer => bytes;
    internal int Index => index;
    internal int Count => count;
    internal bool IsCp932 => cp932;
    internal bool RejectBom => rejectBom;

    internal ScalarReader(Stream input,TextEncoding encoding,int size,bool text=false)
    {
        this.input=input;
        this.size=size;
        cp932=encoding==TextEncoding.Cp932;
        rejectBom=encoding==TextEncoding.Utf8 && !text;
#if NET10_0_OR_GREATER
        bytes=ArrayPool<byte>.Shared.Rent(size);
#else
        bytes=new byte[size];
#endif
        try
        {
            if(encoding==TextEncoding.Utf8Bom && (Take()!=239 || Take()!=187 || Take()!=191))
                throw new ConversionException(4,"UTF-8 BOM が必要です (byte 0)",0);
        }
        catch {Dispose();throw;}
    }
    public void Dispose()
    {
#if NET10_0_OR_GREATER
        ArrayPool<byte>.Shared.Return(bytes,true);
#endif
    }
    // Keep the exception handler out of the per-byte path so Take can be inlined.
    internal bool EnsureBuffer() => index < count || Refill();
    internal void CommitFast(int newIndex)
    {
        Position += newIndex - index;
        index = newIndex;
    }
    bool Refill()
    {
        try { count=input.Read(bytes,0,size); }
        catch(IOException e){throw new ConversionException(4,"入力読込失敗 byte "+Position,Position,e);}
        index=0;
        return count!=0;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    int Take()
    {
        if(index==count && !Refill())return -1;
        Position++;
        return bytes[index++];
    }
    internal int Next()
    {
        long start=Position;
        int b=Take();
        if(b<128)return b;
        if(cp932)
        {
            if((b>=0x81&&b<=0x9f)||(b>=0xe0&&b<=0xfc))
            {
                int low;
                if(index<count){low=bytes[index++];Position++;}
                else{low=Take();if(low<0)throw Invalid(start);}
                b=(b<<8)|low;
            }
            int scalar=CharacterData.Decode932(b);
            if(scalar<0)throw Invalid(start);
            return scalar;
        }
#if NET10_0_OR_GREATER
        // Most Japanese UTF-8 input is three bytes. Leave BOM, overlong and
        // surrogate checks and any split sequence to the general decoder.
        if(b>=0xe1 && b<=0xef && b!=0xed && start!=0 && count-index>=2)
        {
            int mid=bytes[index], last=bytes[index+1];
            if((mid&0xc0)!=0x80 || (last&0xc0)!=0x80)throw Invalid(start);
            index+=2;
            Position+=2;
            return ((b&15)<<12)|((mid&63)<<6)|(last&63);
        }
#endif
        if(b<194 || b>244)throw Invalid(start);
        int length=b<224?2:b<240?3:4;
        int value=b & (127>>length);
        for(int i=1;i<length;i++)
        {
            int trail=Take();
            if((trail&192)!=128)throw Invalid(start);
            value=(value<<6)|(trail&63);
        }
        if((length==3&&value<2048)||(length==4&&value<65536)||
            (value>=0xd800&&value<=0xdfff)||value>0x10ffff)throw Invalid(start);
        if(start==0 && rejectBom && value==0xfeff)throw new ConversionException(4,"UTF-8 BOM を検出 (byte 0)",0);
        return value;
    }
    ConversionException Invalid(long start)=>new ConversionException(4,"不正な "+(cp932?"CP932":"UTF-8")+" byte "+start,start);
}
