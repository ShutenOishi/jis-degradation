using System;
using System.Collections.Generic;
using JisDegradation.Core;

namespace JisDegradation.Reporting
{
    /// <summary>PDF 入力。一つの処理につき新しいインスタンスを用意する。</summary>
    public sealed class Report
    {
        /// <summary>入出力方式、符号化、文字集合、縮退不能時の方針等。</summary>
        public string Conditions { get; set; } = "";
        /// <summary>マップ種別、版。サンプルの場合は明記する。</summary>
        public string Map { get; set; } = "";
        /// <summary>マップの SHA-256。</summary>
        public string MapHash { get; set; } = "";
        /// <summary>文字集合データの版。</summary>
        public string CharsetVersion { get; set; } = "";
        /// <summary>ランタイム名。</summary>
        public string Runtime { get; set; } = "";
        /// <summary>アプリケーション版。</summary>
        public string Version { get; set; } = "";
        /// <summary>入力単位の結果。失敗した入力も含める。</summary>
        public List<ReportFile> Files { get; } = new List<ReportFile>();
        /// <summary>位置別明細の保持上限。AddDetail の初回呼び出し前に指定する。</summary>
        public int DetailLimit { get; set; } = 1000;
        /// <summary>保持上限により省略した位置別明細数。</summary>
        public long Omitted { get; private set; }

        internal List<KeyValuePair<string, DegradationEvent>> Details { get; } =
            new List<KeyValuePair<string, DegradationEvent>>();

        /// <summary>位置別明細を追加。匿名化する場合は置き換えたパスを渡す。</summary>
        public void AddDetail(string path, DegradationEvent item)
        {
            if (DetailLimit < 0) throw new ArgumentOutOfRangeException(nameof(DetailLimit));
            if (Details.Count >= DetailLimit) Omitted++;
            else Details.Add(new KeyValuePair<string, DegradationEvent>(path, item));
        }
    }

    /// <summary>入力 1 件の結果。文字列や標準入力も 1 件とする。</summary>
    public sealed class ReportFile
    {
        /// <summary>表示用のパスまたは入力識別子。</summary>
        public string Path { get; set; } = "";
        /// <summary>結果の短い説明。</summary>
        public string Result { get; set; } = "";
        /// <summary>成功時に true。</summary>
        public bool Success { get; set; }
        /// <summary>失敗時は中断時点までの統計。開始前に失敗した場合は省略可能。</summary>
        public DegradationStatistics Statistics { get; set; }
        /// <summary>処理の経過時間。</summary>
        public TimeSpan Elapsed { get; set; }
    }
}
