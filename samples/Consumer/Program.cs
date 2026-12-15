using System;
using System.IO;
using JisDegradation.Core;
#if REPORT
using JisDegradation.Reporting;
#endif

var map = DegradationMap.Builtin;
var engine = new DegradationEngine(map);
var options = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213 };
var result = engine.Convert("髙﨑𠮷か゚😀", options);
Console.WriteLine(result.OutputText);
if (result.OutputText != "高﨑吉か゚〓" || result.Statistics.Converted != 2 ||
    result.Statistics.Replaced != 1 || result.Statistics.Tokens != 5)
    throw new InvalidDataException("Unexpected conversion");
#if REPORT
var report = new Report { Map = map.Version, MapHash = map.Sha256, CharsetVersion = CharacterData.Version };
report.Files.Add(new ReportFile { Path = "sample", Result = "OK", Statistics = result.Statistics, Success = true });
using var pdf = new MemoryStream();
PdfReport.Write(pdf, report);
if (pdf.Length < 1000) throw new InvalidDataException("Empty PDF");
#endif
