namespace Multiplayer.Common;

public static class HistoryLimits
{
    public const long MiB = 1 << 20;
    public const int MaxUploadMaps = 64;
    public const int MaxUnsavedMapLogs = CommandHandler.MaxUnsavedMapIds;   // 16
    public const int MaxOtherFiles = 64;
    public const long MaxOtherFileBytes = 1 * MiB;
    public const long MaxOtherBytes = 8 * MiB;
    public const int MaxGenerationFiles = 256;
    public const long MaxGenerationBytes = 64 * MiB;
    public const int MaxManifestBytes = 256 * 1024;
    public const long WriteHeadroomBytes = 16 * MiB;                        // rule 1: free >= 2 x B + 16 MiB
    public const int MaxRestoreRequestBytes = 1024;
    public const int MaxPathSegments = 4;
    public const int RestorePointsKept = 3;                                  // tier P
    public const int LabelledKept = 5;                                       // tier K
    public const int AutoKept = 3;                                           // tier A: auto-heal, auto-pin, auto-upgrade
    public const int KeepsFileMaxBytes = 16 * 1024;                          // history/keeps.toml
    public const int ExportsKept = 3;                                        // archives in exports/
    public const long MaxExportLiveFileBytes = 1 * MiB;                      // far beyond any live file cap
    public const int SaveRuleSeconds = 30;                                   // reason Save, spec 3.5
    public const long MaxOpinionPairBytes = 8 * MiB;                         // MaxOpinionBytes in spec 3.7
    public const long MaxIncidentCommandBytes = 4 * MiB;
    public const long MaxTraceBytes = 1 * MiB;
    public const int IncidentsPerAccountPerHour = 2;
    public const int TraceMemorySeconds = 600;
    public const int MismatchReportSeconds = 600;
    public const long MaxModPinBytes = 8 * MiB;
    public const int MaxModPinNameBytes = 15;
    public const int ClientTextChars = 32;                                   // spec 3.11, last paragraph
    public const int ExcludedIssuerSeconds = 1800;                           // Task 20
    public const int SavesPageSize = 10;
}
