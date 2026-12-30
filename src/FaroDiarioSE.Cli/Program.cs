using System.Globalization;
using FaroDiarioSE.Core.Models;
using FaroDiarioSE.Core.Services;

Console.OutputEncoding = System.Text.Encoding.UTF8;

string? dateArg = null;
string? monthArg = null;
string? yearArg = null;
string? outDir = null;
int maxAttempts = 5;
bool highRes = true;
bool latestFlag = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--date":
        case "-d":
            if (i + 1 < args.Length) dateArg = args[++i];
            break;
        case "--month":
            if (i + 1 < args.Length) monthArg = args[++i];
            break;
        case "--year":
            if (i + 1 < args.Length) yearArg = args[++i];
            break;
        case "--out":
        case "-o":
            if (i + 1 < args.Length) outDir = args[++i];
            break;
        case "--max-attempts":
        case "-m":
            if (i + 1 < args.Length && int.TryParse(args[++i], out var m)) maxAttempts = Math.Max(1, m);
            break;
        case "--standard-res":
            highRes = false;
            break;
        case "--latest":
            latestFlag = true;
            break;
        case "--help":
        case "-h":
            PrintHelp();
            return 0;
    }
}

using var api = new IoseApiClient();
var ocr = OcrServiceFactory.CreateBestAvailable();
var pipeline = new DiarioPipelineService(api, ocr, new SearchablePdfGenerator(), new PdfReviewerService());

Console.WriteLine($"Faro Diário SE CLI | Motor OCR: {ocr.EngineName} ({ocr.ActiveLanguageTag})");

List<EditionInfo> editions;
bool organizeBySubfolder = false;

if (!string.IsNullOrWhiteSpace(yearArg))
{
    if (!int.TryParse(yearArg, out var year) || year < 1990 || year > 2100)
    {
        Console.Error.WriteLine($"Ano inválido: '{yearArg}'. Use YYYY (ex.: 2026).");
        return 1;
    }
    organizeBySubfolder = true;
    Console.WriteLine($"Consultando todas as edições do ano {year}...");
    var scanProgress = new Progress<(int Checked, int Total, int Found)>(p =>
        Console.Write($"\rConsultando dias: {p.Checked}/{p.Total} • {p.Found} edição(ões) encontrada(s)...   "));
    editions = await api.GetEditionsByYearAsync(year, scanProgress);
    Console.WriteLine();
}
else if (!string.IsNullOrWhiteSpace(monthArg))
{
    if (!DateOnly.TryParseExact(monthArg + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
    {
        Console.Error.WriteLine($"Mês inválido: '{monthArg}'. Use YYYY-MM (ex.: 2026-12).");
        return 1;
    }
    organizeBySubfolder = true;
    Console.WriteLine($"Consultando todas as edições de {monthStart:MM/yyyy}...");
    var scanProgress = new Progress<(int Checked, int Total, int Found)>(p =>
        Console.Write($"\rConsultando dias: {p.Checked}/{p.Total} • {p.Found} edição(ões) encontrada(s)...   "));
    editions = await api.GetEditionsByMonthAsync(monthStart.Year, monthStart.Month, scanProgress);
    Console.WriteLine();
}
else
{
    DateOnly targetDate;
    if (latestFlag || string.IsNullOrWhiteSpace(dateArg))
    {
        var latest = await api.GetLatestAvailableDateAsync();
        if (latest is null)
        {
            Console.Error.WriteLine("Erro: não foi possível consultar a última edição disponível no portal IOSE.");
            return 1;
        }
        targetDate = latest.Value;
    }
    else if (!DateOnly.TryParseExact(dateArg, new[] { "yyyy-MM-dd", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out targetDate))
    {
        Console.Error.WriteLine($"Data inválida: '{dateArg}'. Use YYYY-MM-DD ou DD/MM/YYYY.");
        return 1;
    }

    editions = await api.GetEditionsByDateAsync(targetDate);
}

if (editions.Count == 0)
{
    Console.WriteLine("Nenhuma edição encontrada para o período informado.");
    return 0;
}

outDir ??= Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
    "FaroDiarioSE");
Directory.CreateDirectory(outDir);

int totalPages = editions.Sum(e => e.PageCount);
Console.WriteLine($"Encontrada(s) {editions.Count} edição(ões) ({totalPages:N0} páginas no total).");

var options = new PipelineOptions
{
    UseHighResolution = highRes,
    MaxReviewAttempts = maxAttempts
};

bool allSucceeded = true;
for (int i = 0; i < editions.Count; i++)
{
    var edition = editions[i];
    var targetDir = organizeBySubfolder
        ? Path.Combine(outDir, edition.Date.ToString("yyyy"), edition.Date.ToString("yyyy-MM"))
        : outDir;
    Directory.CreateDirectory(targetDir);

    var outputPdf = Path.Combine(targetDir, edition.SuggestedFileName);
    Console.WriteLine($"\n[{i + 1}/{editions.Count}] Processando: {edition.DateFormatted} — {edition.DisplayTitle}");
    Console.WriteLine($"Saída: {outputPdf}");

    var progress = new Progress<PipelineProgress>(p =>
    {
        Console.WriteLine($"[{p.OverallPercent,5:F1}%] [{p.Stage}] {p.Message}");
    });

    var result = await pipeline.GenerateAndReviewEditionAsync(edition, outputPdf, options, progress);
    Console.WriteLine(result.Success ? $"✔ {result.SummaryMessage}" : $"✖ {result.SummaryMessage}");

    if (!result.Success)
        allSucceeded = false;
}

return allSucceeded ? 0 : 2;

static void PrintHelp()
{
    Console.WriteLine("""
    Faro Diário SE — Gerador de PDF Pesquisável do Diário Oficial de Sergipe (IOSE)

    Uso:
      faro-diario-se-cli [opções]

    Opções:
      -d, --date <DATA>          Data específica (YYYY-MM-DD ou DD/MM/YYYY). Padrão: última disponível.
          --month <YYYY-MM>      Baixa e processa todas as edições do mês (ex.: --month 2026-12).
          --year <YYYY>          Baixa e processa todas as edições do ano (ex.: --year 2026).
          --latest               Usa a data mais recente publicada no portal IOSE.
      -o, --out <PASTA>          Pasta de saída dos PDFs. Padrão: Documentos/FaroDiarioSE.
      -m, --max-attempts <N>     Máximo de tentativas de revisão/correção automática (padrão: 5).
          --standard-res         Usa resolução padrão em vez de alta resolução (/zoom).
      -h, --help                 Exibe esta ajuda.
    """);
}
