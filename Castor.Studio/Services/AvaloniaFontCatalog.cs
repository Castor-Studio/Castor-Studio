using Avalonia.Media;

namespace CastorApplication.Services;

// GDI+ draws text sources with the system's fonts, the same Avalonia lists here. The list is read
// once: installing a font while the app runs needs a restart to show it.
internal sealed class AvaloniaFontCatalog : IFontCatalog
{
    private readonly Lazy<IReadOnlyList<string>> _families = new(ReadFamilies);
    private readonly Lazy<HashSet<string>> _lookup;

    public AvaloniaFontCatalog()
    {
        _lookup = new(() => new HashSet<string>(_families.Value, StringComparer.OrdinalIgnoreCase));
    }

    public IReadOnlyList<string> Families => _families.Value;

    public bool IsInstalled(string family) => _lookup.Value.Contains(family.Trim());

    private static IReadOnlyList<string> ReadFamilies()
    {
        try
        {
            return FontManager.Current.SystemFonts
                .Select(family => family.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (Exception)
        {
            // No font list is not a reason to refuse text sources: the editor still accepts a typed name.
            return [];
        }
    }
}
