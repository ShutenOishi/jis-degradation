using System;
namespace JisDegradation.Core;

/// <summary>出力文字集合。JIS 出力では共通許容も加える。</summary>
public enum CharacterSet
{
    /// <summary>JIS X 0208:1997</summary>
    JisX0208,
    /// <summary>JIS X 0213:2004</summary>
    JisX0213,
    /// <summary>全スカラー</summary>
    Unicode
}
/// <summary>ファイルまたはバイトストリームの符号化。</summary>
public enum TextEncoding
{
    /// <summary>Windows-31J</summary>
    Cp932,
    /// <summary>BOM なし</summary>
    Utf8,
    /// <summary>BOM 必須</summary>
    Utf8Bom
}
/// <summary>候補が出力できない場合の挙動。</summary>
public enum UnmappableCharacterAction
{
    /// <summary>代替</summary>
    Replace,
    /// <summary>中断</summary>
    Abort,
    /// <summary>削除</summary>
    Remove
}
/// <summary>最終処理。</summary>
public enum DegradationEventType
{
    /// <summary>マップにより出力</summary>
    Converted,
    /// <summary>代替</summary>
    Replaced,
    /// <summary>削除</summary>
    Removed,
    /// <summary>中断</summary>
    Aborted
}
/// <summary>一回の変換条件。処理中の変更は禁止。</summary>
public sealed class DegradationOptions
{
    /// <summary>出力文字集合。</summary>
    public CharacterSet TargetCharacterSet { get; set; } = CharacterSet.JisX0213;
    /// <summary>出力符号化。文字列でも可否を検査。</summary>
    public TextEncoding OutputEncoding { get; set; } = TextEncoding.Utf8Bom;
    /// <summary>縮退不能の処置。</summary>
    public UnmappableCharacterAction UnmappableAction { get; set; }
    /// <summary>再縮退しない一文字。</summary>
    public string ReplacementCharacter { get; set; } = "〓";
    /// <summary>入力バッファのバイト数。</summary>
    public int BufferSize { get; set; } = 65536;
    /// <summary>出力を開く前に呼べる事前検査。</summary>
    public void Validate()
    {
        if (!Enum.IsDefined(typeof(CharacterSet),TargetCharacterSet) ||
            !Enum.IsDefined(typeof(TextEncoding),OutputEncoding) ||
            !Enum.IsDefined(typeof(UnmappableCharacterAction), UnmappableAction) ||
            BufferSize < 1 || BufferSize > 16777216) throw new ArgumentException("変換条件が不正です");
        if (UnmappableAction == UnmappableCharacterAction.Replace &&
            !CharacterSetValidator.CanOutput(ReplacementCharacter,TargetCharacterSet,OutputEncoding))
            throw new ArgumentException("代替文字は出力可能な1文字にしてください");
    }
}
/// <summary>入力一件の統計。失敗時は未確定分も含む。</summary>
public sealed class DegradationStatistics
{
    /// <summary>入力トークン数。</summary>
    public long Tokens { get; internal set; }
    /// <summary>入力スカラー数。</summary>
    public long Scalars { get; internal set; }
    /// <summary>マップ適用回数。最終処理と独立。</summary>
    public long Mapped { get; internal set; }
    /// <summary>未登録のまま通過。</summary>
    public long Unchanged { get; internal set; }
    /// <summary>マップ適用が成功。</summary>
    public long Converted { get; internal set; }
    /// <summary>代替した数。</summary>
    public long Replaced { get; internal set; }
    /// <summary>削除した数。</summary>
    public long Removed { get; internal set; }
    /// <summary>失敗数。</summary>
    public long Errors { get; internal set; }
    /// <summary>読込・変換・保存に失敗した入力を記録する。同じ失敗を二重計上しない。</summary>
    public void RecordFailure() => Errors = Math.Max(1L, Errors);
}
/// <summary>元入力での処理位置と出力内容。</summary>
public sealed class DegradationEvent
{
    /// <summary>1 起点行。</summary>
    public long Line { get; internal set; }
    /// <summary>1 起点トークン列。</summary>
    public long Column { get; internal set; }
    /// <summary>0 起点 UTF-16 位置。</summary>
    public long Offset { get; internal set; }
    /// <summary>BOM 込み 0 起点。文字列では -1。</summary>
    public long ByteOffset { get; internal set; }
    /// <summary>元文字。</summary>
    public string Source { get; internal set; }
    /// <summary>マップ上の先。未登録は null。</summary>
    public string MappedTo { get; internal set; }
    /// <summary>実際の出力。</summary>
    public string Output { get; internal set; }
    /// <summary>判定理由。</summary>
    public string Reason { get; internal set; }
    /// <summary>処理種別。</summary>
    public DegradationEventType Type { get; internal set; }
}
/// <summary>文字列変換結果。</summary>
public sealed class DegradationResult
{
    /// <summary>BOM を付加しない本文。</summary>
    public string OutputText { get; internal set; }
    /// <summary>入力統計。</summary>
    public DegradationStatistics Statistics { get; internal set; }
}
/// <summary>変換エラー。CLI と共通の分類番号を持つ。</summary>
public sealed class ConversionException : Exception
{
    /// <summary>4 入力、5 縮退不能、6 保存、8 レポート。</summary>
    public int Code { get; }
    /// <summary>発生位置。不明なら -1。</summary>
    public long Position { get; }
    /// <summary>原因例外を保持して作成。</summary>
    public ConversionException(int code,string message,long position=-1, Exception inner=null)
        : base(message,inner) { Code=code; Position=position; }
}
