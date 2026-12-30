using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FaroDiarioSE.Core.Models;
using FaroDiarioSE.Core.Services;

namespace FaroDiarioSE.Desktop;

public sealed class SelectableEditionItem : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public EditionInfo Edition { get; init; } = new();

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public string DateTag => $"[{Edition.DateFormatted}]";
    public string DisplayTitle => Edition.DisplayTitle;
    public string FileNameHint => $"→ {Edition.SuggestedFileName}";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private readonly IoseApiClient _apiClient = new();
    private readonly IOcrService? _ocrService;
    private readonly DiarioPipelineService? _pipeline;
    private readonly ObservableCollection<SelectableEditionItem> _editions = new();

    private CancellationTokenSource? _cts;
    private string? _lastGeneratedPdfPath;
    private bool _isBatchMode;

    public MainWindow()
    {
        InitializeComponent();

        EditionsListBox.ItemsSource = _editions;

        var defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "FaroDiarioSE");
        OutputFolderTextBox.Text = defaultDir;

        var today = DateTime.Today;
        MonthComboBox.SelectedIndex = today.Month - 1;
        YearNumericUpDown.Value = today.Year;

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

    private void PeriodModeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DayPickerPanel is null || MonthYearPanel is null || MonthComboBox is null || BatchInfoBanner is null)
            return;

        int mode = PeriodModeComboBox.SelectedIndex;
        DayPickerPanel.IsVisible = mode == 0;
        MonthYearPanel.IsVisible = mode == 1 || mode == 2;
        MonthComboBox.IsVisible = mode == 1;
        BatchInfoBanner.IsVisible = mode == 1 || mode == 2;
    }

    private async Task LoadLatestDateAndEditionsAsync()
    {
        PeriodModeComboBox.SelectedIndex = 0;
        SetBusy(true, "Consultando última edição disponível...");
        try
        {
            var latest = await _apiClient.GetLatestAvailableDateAsync();
            var targetDate = latest ?? DateOnly.FromDateTime(DateTime.Today);
            EditionDatePicker.SelectedDate = targetDate.ToDateTime(TimeOnly.MinValue);
            MonthComboBox.SelectedIndex = targetDate.Month - 1;
            YearNumericUpDown.Value = targetDate.Year;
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
        int mode = PeriodModeComboBox.SelectedIndex;
        _cts = new CancellationTokenSource();
        SetBusy(true, "Buscando edições no site da IOSE...");

        try
        {
            if (mode == 0)
            {
                if (EditionDatePicker.SelectedDate is not DateTime dt)
                {
                    ProgressStatusText.Text = "Selecione uma data primeiro.";
                    return;
                }
                _isBatchMode = false;
                await FetchEditionsForDateAsync(DateOnly.FromDateTime(dt), _cts.Token);
            }
            else if (mode == 1)
            {
                int year = (int)(YearNumericUpDown.Value ?? DateTime.Today.Year);
                int month = Math.Clamp(MonthComboBox.SelectedIndex + 1, 1, 12);
                _isBatchMode = true;
                await FetchEditionsForMonthAsync(year, month, _cts.Token);
            }
            else
            {
                int year = (int)(YearNumericUpDown.Value ?? DateTime.Today.Year);
                _isBatchMode = true;
                await FetchEditionsForYearAsync(year, _cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            DateStatusText.Text = "Busca cancelada.";
            AppendLog("[CANCELADO] Busca de edições cancelada pelo usuário.");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, "Pronto.");
        }
    }

    private async Task FetchEditionsForDateAsync(DateOnly date, CancellationToken ct = default)
    {
        _editions.Clear();
        DateStatusText.Text = $"Consultando {date:dd/MM/yyyy}...";
        AppendLog($"Consultando edições publicadas em {date:dd/MM/yyyy}...");

        try
        {
            var found = await _apiClient.GetEditionsByDateAsync(date, ct);
            PopulateEditions(found, $"{date:dd/MM/yyyy}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DateStatusText.Text = "Erro ao consultar o site da IOSE.";
            AppendLog($"[ERRO] Falha ao consultar edições: {ex.Message}");
        }
    }

    private async Task FetchEditionsForMonthAsync(int year, int month, CancellationToken ct)
    {
        _editions.Clear();
        var label = $"{month:D2}/{year}";
        DateStatusText.Text = $"Consultando dias de {label}...";
        AppendLog($"Consultando todas as edições publicadas no mês {label}...");

        var progress = new Progress<(int CheckedDays, int TotalDays, int FoundEditions)>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                MainProgressBar.Value = 100.0 * p.CheckedDays / Math.Max(1, p.TotalDays);
                DateStatusText.Text = $"Consultando {p.CheckedDays}/{p.TotalDays} dias ({p.FoundEditions} edições)...";
            });
        });

        try
        {
            var found = await _apiClient.GetEditionsByMonthAsync(year, month, progress, ct);
            PopulateEditions(found, $"mês {label}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DateStatusText.Text = "Erro ao consultar o mês no site da IOSE.";
            AppendLog($"[ERRO] Falha ao consultar mês {label}: {ex.Message}");
        }
        finally
        {
            MainProgressBar.Value = 0;
        }
    }

    private async Task FetchEditionsForYearAsync(int year, CancellationToken ct)
    {
        _editions.Clear();
        DateStatusText.Text = $"Consultando dias do ano {year}...";
        AppendLog($"Consultando todas as edições publicadas no ano {year} (pode levar alguns segundos)...");

        var progress = new Progress<(int CheckedDays, int TotalDays, int FoundEditions)>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                MainProgressBar.Value = 100.0 * p.CheckedDays / Math.Max(1, p.TotalDays);
                DateStatusText.Text = $"Consultando {p.CheckedDays}/{p.TotalDays} dias ({p.FoundEditions} edições)...";
            });
        });

        try
        {
            var found = await _apiClient.GetEditionsByYearAsync(year, progress, ct);
            PopulateEditions(found, $"ano {year}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DateStatusText.Text = "Erro ao consultar o ano no site da IOSE.";
            AppendLog($"[ERRO] Falha ao consultar ano {year}: {ex.Message}");
        }
        finally
        {
            MainProgressBar.Value = 0;
        }
    }

    private void PopulateEditions(List<EditionInfo> found, string periodLabel)
    {
        _editions.Clear();
        if (found.Count == 0)
        {
            DateStatusText.Text = $"Nenhuma edição encontrada em {periodLabel}.";
            EditionsHeaderText.Text = "Edições encontradas para o período selecionado";
            AppendLog($"Nenhuma edição publicada em {periodLabel}.");
            return;
        }

        foreach (var ed in found)
            _editions.Add(new SelectableEditionItem { Edition = ed, IsSelected = true });

        int totalPages = found.Sum(e => e.PageCount);
        DateStatusText.Text = $"{found.Count} edição(ões) • {totalPages:N0} páginas em {periodLabel}.";
        EditionsHeaderText.Text = $"Edições encontradas ({found.Count} edições • {totalPages:N0} páginas no total)";
        AppendLog($"Encontradas {found.Count} edição(ões) ({totalPages:N0} páginas) em {periodLabel}.");
    }

    private void SelectAllButton_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _editions)
            item.IsSelected = true;
    }

    private void UnselectAllButton_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _editions)
            item.IsSelected = false;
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
                var targetDir = _isBatchMode
                    ? Path.Combine(outputDir, edition.Date.ToString("yyyy"), edition.Date.ToString("yyyy-MM"))
                    : outputDir;
                Directory.CreateDirectory(targetDir);

                var outputPath = Path.Combine(targetDir, edition.SuggestedFileName);

                AppendLog(new string('─', 64));
                AppendLog($"[{idx + 1}/{selected.Count}] Iniciando ({edition.DateFormatted}): {edition.DisplayTitle}");
                AppendLog($"Destino: {outputPath}");

                var progress = new Progress<PipelineProgress>(p =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        double overall = ((idx * 100.0) + p.OverallPercent) / selected.Count;
                        MainProgressBar.Value = Math.Clamp(overall, 0, 100);
                        ProgressStatusText.Text = $"[{idx + 1}/{selected.Count}] {p.Message}";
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
        PeriodModeComboBox.IsEnabled = !busy;
        EditionDatePicker.IsEnabled = !busy;
        MonthComboBox.IsEnabled = !busy;
        YearNumericUpDown.IsEnabled = !busy;
        SearchDateButton.IsEnabled = !busy;
        LatestDateButton.IsEnabled = !busy;
        SelectAllButton.IsEnabled = !busy;
        UnselectAllButton.IsEnabled = !busy;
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
