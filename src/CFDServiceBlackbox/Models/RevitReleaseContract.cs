namespace CFDServiceBlackbox.Models;

/// <summary>
/// The currently active Revit/Executor release contract. Historical evidence
/// keeps its original contract id and version; new runs use these constants.
/// </summary>
public static class RevitReleaseContract
{
    public const string CurrentVersion = "2.0.12";
    public const string PreviousVersion = "2.0.11";
    public const string ContractId = "revit-executor-formal-2.0.12";

    public const string CanonicalSetupPath = "/downloads/revit/2.0.12/CopilotForDesign-Setup.exe";
    public const string CompatibleSetupPath = "/downloads/revit/production/2.0.12/CopilotForDesign-Setup.exe";
    public const string CompatibleOtherSetupPath = "/downloads/revit/production/2.0.12/other.exe";
    public const string CanonicalUpdatePath = "/downloads/revit/updates/production/2.0.12/CopilotForDesign-Update.zip";

    public const long SetupSizeBytes = 805376;
    public const string SetupSha256 = "7ed91951e7461b068c2a3a705dec45e3927d94cacdc19e3a5e3c9bef7a9911b4";
    public const long UpdateSizeBytes = 793168;
    public const string UpdateSha256 = "33786ab5d28517261e119d73b27ea991080e499920d5b2a8c6f814c52f6f055d";
}
