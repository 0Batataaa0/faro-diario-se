using System.Globalization;
using FaroDiarioSE.Core.Models;
using FaroDiarioSE.Core.Services;

Console.OutputEncoding = System.Text.Encoding.UTF8;

string? dateArg = null;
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

var editions = await api.GetEditionsByDateAsync(targetDate);
if (editions.Count == 0)
{
    Console.WriteLine($"Nenhuma edição encontrada para {targetDate:dd/MM/yyyy}.");
    return 0;
}

outDir ??= Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
    "FaroDiarioSE");
Directory.CreateDirectory(outDir);

Console.WriteLine($"Encontrada(s) {editions.Count} edição(ões) em {targetDate:dd/MM/yyyy}:");
foreach (var e in editions)
    Console.WriteLine($"  - {e.DisplayTitle} (ID {e.Id})");

var options = new PipelineOptions
{
    UseHighResolution = highRes,
    MaxReviewAttempts = maxAttempts
};

bool allSucceeded = true;
foreach (var edition in editions)
{
    var outputPdf = Path.Combine(outDir, edition.SuggestedFileName);
    Console.WriteLine($"\nProcessando: {edition.DisplayTitle}");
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
      -d, --date <DATA>          Data da edição (YYYY-MM-DD ou DD/MM/YYYY). Padrão: última disponível.
          --latest               Usa a data mais recente publicada no portal IOSE.
      -o, --out <PASTA>          Pasta de saída dos PDFs. Padrão: Documentos/FaroDiarioSE.
      -m, --max-attempts <N>     Máximo de tentativas de revisão/correção automática (padrão: 5).
          --standard-res         Usa resolução padrão em vez de alta resolução (/zoom).
      -h, --help                 Exibe esta ajuda.
    """);
}
