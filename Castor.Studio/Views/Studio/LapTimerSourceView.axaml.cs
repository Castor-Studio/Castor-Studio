using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CastorApplication.ViewModels.CustomSources;

namespace CastorApplication.Views.Studio;

public partial class LapTimerSourceView : UserControl
{
    private static readonly FilePickerFileType CsvFiles = new("Tableau CSV") { Patterns = ["*.csv"] };

    // With a byte order mark, so Excel reads the accents right.
    private static readonly Encoding CsvEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public LapTimerSourceView()
    {
        InitializeComponent();
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LapTimerSourceViewModel lapTimer || TopLevel.GetTopLevel(this) is not { } topLevel) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter les tours",
            SuggestedFileName = $"{lapTimer.Name}.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [CsvFiles]
        });
        if (file?.TryGetLocalPath() is not { } path) return;

        try
        {
            await File.WriteAllTextAsync(path, lapTimer.ExportCsv(), CsvEncoding);
            lapTimer.ReportExport(Path.GetFileName(path), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lapTimer.ReportExport(Path.GetFileName(path), exception.Message);
        }
    }
}
