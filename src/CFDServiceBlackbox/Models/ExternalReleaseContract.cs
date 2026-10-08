using System.Text.Json.Serialization;
using CFDServiceBlackbox.Transport;

namespace CFDServiceBlackbox.Models;

public sealed record PublishedArtifactContract(
    string CaseId,
    string Path,
    BlackboxArtifactKind Kind,
    long SizeBytes,
    [property: JsonIgnore] string Sha256)
{
    public string FileName => Path[(Path.LastIndexOf('/') + 1)..];
}

public static class ExternalReleaseContract
{
    public const string AutocadVersion = "1.0.9";
    public const string AutocadPreviousVersion = "1.0.6";
    public const string AutocadSetupPath = "/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe";
    public const string AutocadUpdatePath = "/downloads/autocad/updates/production/1.0.9/CopilotForDesign.AutoCAD-Update.zip";
    public const long AutocadUpdateSizeBytes = 768122;
    public const string AutocadUpdateSha256 = "e7a8ae8081f72addfb11e669dc618898ab02fe5fabfe8161cf5b93b55688bc83";

    public static IReadOnlyList<PublishedArtifactContract> Artifacts { get; } =
    [
        new("R1-AUTOCAD-SETUP", AutocadSetupPath, BlackboxArtifactKind.SetupExecutable, 778240,
            "b8fbce84cf6e743777500733eb7e9490a0bf3246de6c0a48ed6606a6138e50f0"),
        new("R1-AUTOCAD-UPDATE", AutocadUpdatePath, BlackboxArtifactKind.UpdateZip, AutocadUpdateSizeBytes, AutocadUpdateSha256),
        RevitArtifact("2.0.11", false, 804864, "f7c14e8dd32a07ffa3f7196040f0a015a2f73ad056a03d6eeff4bf0412f4e4cb"),
        RevitArtifact("2.0.11", true, 792917, "7a7a7ebb62817d54370ea4915803ce23501db44b0f01f102821cb098489e5e08"),
        RevitArtifact("2.0.10", false, 798720, "2061f06673f6c2985e2f515db1abc38292b7091052a4152ff335d75b98dfa21c"),
        RevitArtifact("2.0.10", true, 786633, "2858b393349b870c521181e4dbf71beae6b695dcd582adc8fb959e2989441d42"),
        RevitArtifact("2.0.9", false, 797184, "be90ba9e22829dfc77178b6e70f87a9b3c90ed7d42c4bb1fb0dbdb60b8174213"),
        RevitArtifact("2.0.9", true, 785862, "d8601ecffc21a31f08ca1dfe3bde7a13ba88ecce7e8411bcc4a6b1a23b54536a"),
        RevitArtifact("2.0.8", false, 797184, "5aa4de3bfe6587ad6fbc2a628aa4077a9efd7e919c9f3f3672dbcd9013bb0a44"),
        RevitArtifact("2.0.8", true, 785811, "517ae2026d18cf2d707ab69f977803a9ce0f68cabe2d5f1de57936c0d6a1d2c2"),
        RevitArtifact("2.0.7", false, 795648, "d32c6b107c4fc7689f300822ef412117f1c56c41dce21f0f1f331c76079613d1"),
        RevitArtifact("2.0.7", true, 784141, "5bfe83640647032cec13e972a9bf784c6bdbf05db0b3b1657d4b43b368e2bf2c"),
        RevitArtifact("2.0.6", false, 795648, "4ba4c4ffc13b01c781e088e9430d43b0c940a6ae1b789eef42cc54b1e6c2f0bd"),
        RevitArtifact("2.0.6", true, 784114, "4dd030a816b65b2a0b8a7ab3fcd0cb1bab79921a5b4039385655e9dc364bbd36"),
        new("R1-HISTORY-AUTOCAD-1-0-6-SETUP", "/downloads/autocad/1.0.6/CopilotForDesign-AutoCAD-Setup.exe",
            BlackboxArtifactKind.SetupExecutable, 775680, "4708a3337ae41e79d3808a8d62a0da619770a9f00d22999d5b6c69bb93da0b54")
    ];

    public static IReadOnlyList<string> AutocadRedirectVersions { get; } = ["1.0.3", "1.0.5"];

    public static bool TryGetArtifact(string caseId, out PublishedArtifactContract artifact)
    {
        artifact = Artifacts.FirstOrDefault(item => string.Equals(item.CaseId, caseId, StringComparison.Ordinal))!;
        return artifact is not null;
    }

    private static PublishedArtifactContract RevitArtifact(string version, bool update, long sizeBytes, string sha256) =>
        new($"R1-HISTORY-REVIT-{version.Replace('.', '-')}-{(update ? "UPDATE" : "SETUP")}",
            update ? $"/downloads/revit/updates/production/{version}/CopilotForDesign-Update.zip"
                : $"/downloads/revit/{version}/CopilotForDesign-Setup.exe",
            update ? BlackboxArtifactKind.UpdateZip : BlackboxArtifactKind.SetupExecutable, sizeBytes, sha256);
}
