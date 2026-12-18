using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CastorApplication.ViewModels.CustomSources;

namespace CastorApplication.Views.Studio;

public partial class LowerThirdSourceView : UserControl
{
    private static readonly FilePickerFileType CsvFiles = new("Liste CSV") { Patterns = ["*.csv"] };

    // With a byte order mark, so Excel reads the accents right.
    private static readonly Encoding CsvEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public LowerThirdSourceView()
    {
        InitializeComponent();
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LowerThirdSourceViewModel lowerThird || TopLevel.GetTopLevel(this) is not { } topLevel) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer des intervenants",
            AllowMultiple = false,
            FileTypeFilter = [CsvFiles]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;

        try
        {
            // Excel may save in the system's ANSI code page: a file that is not valid UTF-8 is read
            // as Latin-1, which keeps the accents of French names.
            var bytes = await File.ReadAllBytesAsync(path);
            lowerThird.ImportCsv(Decode(bytes), Path.GetFileName(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lowerThird.ReportImportFailure(exception.Message);
        }
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LowerThirdSourceViewModel lowerThird || TopLevel.GetTopLevel(this) is not { } topLevel) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter les intervenants",
            SuggestedFileName = $"{lowerThird.Name}.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [CsvFiles]
        });
        if (file?.TryGetLocalPath() is not { } path) return;

        try
        {
            await File.WriteAllTextAsync(path, lowerThird.ExportCsv(), CsvEncoding);
            lowerThird.ReportExport(Path.GetFileName(path), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lowerThird.ReportExport(Path.GetFileName(path), exception.Message);
        }
    }

    private static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
