namespace CastorApplication.Services;

/// <summary>The font families installed on this machine, as text sources can use them.</summary>
public interface IFontCatalog
{
    /// <summary>Family names, sorted for reading.</summary>
    IReadOnlyList<string> Families { get; }

    bool IsInstalled(string family);
}
