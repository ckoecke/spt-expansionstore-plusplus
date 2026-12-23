using SPTarkov.Server.Core.Models.Spt.Mod;

namespace ExpansionStorePlusPlus;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.goldini50.expansionstoreplusplus";
    public string Name { get; init; } = "Expansion Store++";
    public string Author { get; init; } = "Goldini50";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}
