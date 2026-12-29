using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FaroDiarioSE.Core.Models;
using FaroDiarioSE.Core.Services;

namespace FaroDiarioSE.Desktop;

public sealed class SelectableEditionItem
{
    public EditionInfo Edition { get; init; } = new();
    public bool IsSelected { get; set; } = true;
    public string DisplayTitle => Edition.DisplayTitle;
    public string FileNameHint => $"→ {Edition.SuggestedFileName}";
}

public partial class MainWindow : Window
{
    private readonly IoseApiClient _apiClient = new();
    private readonly IOcrService? _ocrService;
    private readonly DiarioPipelineService? _pipeline;
    private readonly ObservableCollection<SelectableEditionItem> _editions = new();

    private CancellationTokenSource? _cts;
    private string? _lastGeneratedPdfPath;

    public MainWindow()
    {
        InitializeComponent();

        EditionsListBox.ItemsSource = _editions;

        var defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "FaroDiarioSE");
        OutputFolderTextBox.Text = defaultDir;

        try
        {
            _ocrService = OcrServiceFactory.CreateBestAvailable();
            OcrBadgeText.Text = $"{_ocrService.EngineName} ({_ocrService.ActiveLanguageTag})";
            _pipeline = new DiarioPipelineService(
                _apiClient,
                _ocrService,
                new SearchablePdfGenerator(),
                new PdfReviewerService());
        }
        catch (Exception ex)
        {
            OcrBadgeText.Text = "OCR indisponível";
            AppendLog($"[AVISO OCR] {ex.Message}");
        }

        Opened += MainWindow_Opened;
        Closed += (_, _) => _apiClient.Dispose();
    }

    private async void MainWindow_Opened(object? sender, EventArgs e)
    {
        AppendLog("Faro Diário SE iniciado. Conectando ao portal IOSE (https://iose.se.gov.br/diario-oficial)...");
        await LoadLatestDateAndEditionsAsync();
    }

    private async Task LoadLatestDateAndEditionsAsync()
    {
        SetBusy(true, "Consultando última edição disponível...");
        try
        {
            var latest = await _apiClient.GetLatestAvailableDateAsync();
            var targetDate = latest ?? DateOnly.FromDateTime(DateTime.Today);
            EditionDatePicker.SelectedDate = targetDate.ToDateTime(TimeOnly.MinValue);
            await FetchEditionsForDateAsync(targetDate);
        }
        catch (Exception ex)
        {
            EditionDatePicker.SelectedDate = DateTime.Today;
            DateStatusText.Text = "Não foi possível consultar a última data automaticamente.";
            AppendLog($"[AVISO] {ex.Message}");
        }
        finally
        {
            SetBusy(false, "Pronto.");
        }
    }

    private async void LatestDateButton_Click(object? sender, RoutedEventArgs e)
    {
        await LoadLatestDateAndEditionsAsync();
    }

    private async void SearchDateButton_Click(object? sender, RoutedEventArgs e)
    {
        if (EditionDatePicker.SelectedDate is not DateTime dt)
        {
            ProgressStatusText.Text = "Selecione uma data primeiro.";
            return;
        }

        SetBusy(true, "Buscando edições no site da IOSE...");
        try
        {
            await FetchEditionsForDateAsync(DateOnly.FromDateTime(dt));
        }
        finally
        {
            SetBusy(false, "Pronto.");
        }
    }

    private async Task FetchEditionsForDateAsync(DateOnly date)
    {
        _editions.Clear();
        DateStatusText.Text = $"Consultando {date:dd/MM/yyyy}...";
        AppendLog($"Consultando edições publicadas em {date:dd/MM/yyyy}...");

        try
        {
            var found = await _apiClient.GetEditionsByDateAsync(date);
            if (found.Count == 0)
            {
                DateStatusText.Text = $"Nenhuma edição encontrada em {date:dd/MM/yyyy}.";
                AppendLog($"Nenhuma edição publicada em {date:dd/MM/yyyy}.");
                return;
            }

            foreach (var ed in found)
            {
                _editions.Add(new SelectableEditionItem { Edition = ed, IsSelected = true });
                AppendLog($"  • Encontrada: {ed.DisplayTitle} (ID {ed.Id})");
            }

            DateStatusText.Text = $"{found.Count} edição(ões) encontrada(s) em {date:dd/MM/yyyy}.";
        }
        catch (Exception ex)
        {
            DateStatusText.Text = "Erro ao consultar o site da IOSE.";
            AppendLog($"[ERRO] Falha ao consultar edições: {ex.Message}");
        }
    }

    private async void BrowseFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha a pasta para salvar os PDFs do Diário Oficial",
            AllowMultiple = false
        });

        var chosen = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            OutputFolderTextBox.Text = chosen;
        }
    }

    private async void GenerateButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_pipeline is null)
        {
            ProgressStatusText.Text = "Motor OCR não disponível. Veja as instruções no log.";
            AppendLog("[ERRO] Nenhum motor OCR disponível neste sistema. Instale o Tesseract OCR (macOS: brew install tesseract tesseract-lang | Linux: sudo apt install tesseract-ocr tesseract-ocr-por).");
            return;
        }

        var selected = _editions.Where(x => x.IsSelected).Select(x => x.Edition).ToList();
        if (selected.Count == 0)
        {
            ProgressStatusText.Text = "Selecione pelo menos uma edição para gerar o PDF.";
            return;
        }

        var outputDir = (OutputFolderTextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            ProgressStatusText.Text = "Informe uma pasta de destino válida.";
            return;
        }

        Directory.CreateDirectory(outputDir);

        int maxAttempts = 5;
        if (MaxAttemptsComboBox.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Content?.ToString(), out var parsedAttempts))
        {
            maxAttempts = parsedAttempts;
        }

        var options = new PipelineOptions
        {
            UseHighResolution = HighResCheckBox.IsChecked == true,
            MaxReviewAttempts = maxAttempts,
            MaxDownloadConcurrency = 4
        };

        _cts = new CancellationTokenSource();
        SetBusy(true, "Iniciando geração e revisão...");
        OpenPdfButton.IsEnabled = false;
        MainProgressBar.Value = 0;

        int successCount = 0;
        int failCount = 0;

        try
        {
            for (int idx = 0; idx < selected.Count; idx++)
            {
                var edition = selected[idx];
                var outputPath = Path.Combine(outputDir, edition.SuggestedFileName);

                AppendLog(new string('─', 64));
                AppendLog($"[{idx + 1}/{selected.Count}] Iniciando: {edition.DisplayTitle}");
                AppendLog($"Destino: {outputPath}");

                var progress = new Progress<PipelineProgress>(p =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        double overall = ((idx * 100.0) + p.OverallPercent) / selected.Count;
                        MainProgressBar.Value = Math.Clamp(overall, 0, 100);
                        ProgressStatusText.Text = p.Message;
                        AppendLog($"[{p.Stage}] {p.Message}");
                    });
                });

                var result = await _pipeline.GenerateAndReviewEditionAsync(
                    edition,
                    outputPath,
                    options,
                    progress,
                    _cts.Token);

                if (result.Success)
                {
                    successCount++;
                    _lastGeneratedPdfPath = result.OutputPdfPath;
                    OpenPdfButton.IsEnabled = File.Exists(_lastGeneratedPdfPath);
                    AppendLog($"✔ APROVADO SEM ERROS: {result.SummaryMessage}");
                }
                else
                {
                    failCount++;
                    AppendLog($"✖ FALHA NA REVISÃO: {result.SummaryMessage}");
                    if (result.FinalReview is not null)
                    {
                        foreach (var err in result.FinalReview.Errors)
                            AppendLog($"    - {err.Message}");
                    }
                }
            }

            ProgressStatusText.Text = failCount == 0
                ? $"Concluído! {successCount} PDF(s) gerado(s) e aprovado(s) sem erros."
                : $"Concluído com avisos: {successCount} aprovado(s), {failCount} com erro(s).";
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText.Text = "Operação cancelada pelo usuário.";
            AppendLog("[CANCELADO] Processo interrompido pelo usuário.");
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = "Erro durante o processamento.";
            AppendLog($"[ERRO FATAL] {ex.Message}");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, ProgressStatusText.Text ?? "Pronto.");
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelButton.IsEnabled = false;
        ProgressStatusText.Text = "Cancelando...";
    }

    private void OpenPdfButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastGeneratedPdfPath) && File.Exists(_lastGeneratedPdfPath))
            OpenWithDefaultApp(_lastGeneratedPdfPath);
    }

    private void OpenFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        var dir = (OutputFolderTextBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
            OpenWithDefaultApp(dir);
        }
    }

    private void ClearLogButton_Click(object? sender, RoutedEventArgs e)
    {
        LogTextBox.Text = string.Empty;
    }

    private void SetBusy(bool busy, string status)
    {
        EditionDatePicker.IsEnabled = !busy;
        SearchDateButton.IsEnabled = !busy;
        LatestDateButton.IsEnabled = !busy;
        EditionsListBox.IsEnabled = !busy;
        OutputFolderTextBox.IsEnabled = !busy;
        BrowseFolderButton.IsEnabled = !busy;
        HighResCheckBox.IsEnabled = !busy;
        MaxAttemptsComboBox.IsEnabled = !busy;
        GenerateButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy && _cts is not null;
        ProgressStatusText.Text = status;
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogTextBox.Text = (LogTextBox.Text ?? string.Empty) + line;
        LogTextBox.CaretIndex = LogTextBox.Text.Length;
    }

    private static void OpenWithDefaultApp(string targetPath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", new[] { targetPath });
            }
            else
            {
                Process.Start("xdg-open", new[] { targetPath });
            }
        }
        catch
        {
            // Ignore shell launch errors
        }
    }
}
