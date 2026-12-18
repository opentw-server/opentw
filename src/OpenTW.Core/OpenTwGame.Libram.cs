namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private string GetLibramPlanetDescription(PlanetClass planetClass) =>
        _planetCatalog.FirstOrDefault(entry => entry.BaseClass == planetClass)?
            .Description.ReplaceLineEndings("\r\n") ??
        "No information available.";
}
