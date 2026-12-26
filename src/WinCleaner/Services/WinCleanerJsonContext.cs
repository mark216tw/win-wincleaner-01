using System.Text.Json.Serialization;
using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(List<ExclusionRule>))]
[JsonSerializable(typeof(List<CustomScanRule>))]
[JsonSerializable(typeof(List<QuarantineEntry>))]
[JsonSerializable(typeof(CleanupHistoryState))]
internal sealed partial class WinCleanerJsonContext : JsonSerializerContext
{
}
