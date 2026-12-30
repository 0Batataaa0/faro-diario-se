import * as pdfjsLib from "https://cdn.jsdelivr.net/npm/pdfjs-dist@4.10.38/build/pdf.min.mjs";

pdfjsLib.GlobalWorkerOptions.workerSrc =
  "https://cdn.jsdelivr.net/npm/pdfjs-dist@4.10.38/build/pdf.worker.min.mjs";

const IOSE_BASE = "https://iose.se.gov.br";
const TARGET_PAGE_WIDTH_PT = 595.28;

// DOM Elements
const periodModeSelect = document.getElementById("periodModeSelect");
const dayPickerGroup = document.getElementById("dayPickerGroup");
const monthYearGroup = document.getElementById("monthYearGroup");
const dateInput = document.getElementById("dateInput");
const monthSelect = document.getElementById("monthSelect");
const yearInput = document.getElementById("yearInput");
const batchWarningBanner = document.getElementById("batchWarningBanner");
const searchDateBtn = document.getElementById("searchDateBtn");
const latestDateBtn = document.getElementById("latestDateBtn");
const dateStatus = document.getElementById("dateStatus");
const editionsHeader = document.getElementById("editionsHeader");
const selectAllBtn = document.getElementById("selectAllBtn");
const unselectAllBtn = document.getElementById("unselectAllBtn");
const editionsList = document.getElementById("editionsList");
const highResCheckbox = document.getElementById("highResCheckbox");
const maxAttemptsSelect = document.getElementById("maxAttemptsSelect");
const generateBtn = document.getElementById("generateBtn");
const cancelBtn = document.getElementById("cancelBtn");
const progressStatus = document.getElementById("progressStatus");
const progressBar = document.getElementById("progressBar");
const downloadsArea = document.getElementById("downloadsArea");
const logOutput = document.getElementById("logOutput");
const clearLogBtn = document.getElementById("clearLogBtn");

let currentEditions = [];
let abortController = null;
let ocrWorker = null;

function log(msg) {
  const now = new Date().toTimeString().slice(0, 8);
  logOutput.textContent += `[${now}] ${msg}\n`;
  logOutput.scrollTop = logOutput.scrollHeight;
}

function setProgress(pct, text) {
  progressBar.style.width = `${Math.max(0, Math.min(100, pct))}%`;
  progressStatus.textContent = text;
}

function setBusy(busy) {
  periodModeSelect.disabled = busy;
  dateInput.disabled = busy;
  monthSelect.disabled = busy;
  yearInput.disabled = busy;
  searchDateBtn.disabled = busy;
  latestDateBtn.disabled = busy;
  selectAllBtn.disabled = busy;
  unselectAllBtn.disabled = busy;
  highResCheckbox.disabled = busy;
  maxAttemptsSelect.disabled = busy;
  generateBtn.disabled = busy;
  cancelBtn.disabled = !busy || !abortController;
  for (const cb of editionsList.querySelectorAll("input[type=checkbox]")) {
    cb.disabled = busy;
  }
}

function updatePeriodModeUI() {
  const mode = periodModeSelect.value;
  dayPickerGroup.classList.toggle("hidden", mode !== "day");
  monthYearGroup.classList.toggle("hidden", mode === "day");
  monthSelect.classList.toggle("hidden", mode !== "month");
  batchWarningBanner.classList.toggle("hidden", mode === "day");
}

// --- IOSE API Client ---
async function getLatestAvailableDate() {
  const res = await fetch(`${IOSE_BASE}/apifront/portal/edicoes/ultimas_edicoes.json?subtheme=false`);
  if (!res.ok) throw new Error(`HTTP ${res.status} ao consultar últimas edições`);
  const data = await res.json();
  const first = data?.itens?.[0]?.data;
  if (first && /^\d{2}\/\d{2}\/\d{4}$/.test(first.trim())) {
    const [dd, mm, yyyy] = first.trim().split("/");
    return `${yyyy}-${mm}-${dd}`;
  }
  return new Date().toISOString().slice(0, 10);
}

async function getEditionsByDate(isoDate, signal) {
  const res = await fetch(`${IOSE_BASE}/apifront/portal/edicoes/edicoes_from_data/${isoDate}.json`, { signal });
  if (!res.ok) throw new Error(`HTTP ${res.status} ao consultar data ${isoDate}`);
  const data = await res.json();
  if (!data || data.erro || !Array.isArray(data.itens) || data.itens.length === 0) {
    return [];
  }

  return data.itens
    .map((item) => {
      const id = Number(item.id);
      const supplement =
        (item.suplemento_nome && String(item.suplemento_nome).trim()) ||
        (typeof item.suplemento === "string" && item.suplemento.trim() !== "0" ? item.suplemento.trim() : "") ||
        (typeof item.suplemento === "number" && item.suplemento > 0 ? "Suplemento" : "");
      const numero = item.numero != null ? String(item.numero).trim() : "";
      const paginas = Number(item.paginas) || 0;
      const tipo = (item.tipo_edicao_nome || "Diário Oficial do Estado de Sergipe").trim();
      const supPart = supplement ? "_Suplemento" : "";
      const numPart = numero ? `Ed${numero}` : `ID${id}`;
      return {
        id,
        isoDate,
        dateFormatted: item.data || isoDate.split("-").reverse().join("/"),
        supplement,
        isSupplement: Boolean(supplement),
        numero,
        paginas,
        tipo,
        displayTitle: supplement
          ? `${tipo} — ${supplement} (Ed. ${numero} • ${paginas} págs.)`
          : `${tipo} (Ed. ${numero} • ${paginas} págs.)`,
        suggestedFileName: `Diario_Oficial_SE_${isoDate}_${numPart}${supPart}.pdf`,
      };
    })
    .filter((e) => e.id > 0)
    .sort((a, b) => (a.isSupplement ? 1 : 0) - (b.isSupplement ? 1 : 0) || a.id - b.id);
}

async function getEditionsByDateRange(startDate, endDate, signal, onProgress) {
  const today = new Date();
  today.setHours(0, 0, 0, 0);
  const clampedEnd = endDate > today ? today : endDate;

  const dates = [];
  for (let d = new Date(startDate); d <= clampedEnd; d.setDate(d.getDate() + 1)) {
    const yyyy = d.getFullYear();
    const mm = String(d.getMonth() + 1).padStart(2, "0");
    const dd = String(d.getDate()).padStart(2, "0");
    dates.push(`${yyyy}-${mm}-${dd}`);
  }

  const total = dates.length;
  let checked = 0;
  const foundMap = new Map();
  let cursor = 0;

  async function worker() {
    while (cursor < dates.length) {
      if (signal.aborted) throw new DOMException("Cancelado", "AbortError");
      const iso = dates[cursor++];
      try {
        const list = await getEditionsByDate(iso, signal);
        for (const ed of list) {
          foundMap.set(ed.id, ed);
        }
      } catch (err) {
        if (err.name === "AbortError") throw err;
      }
      checked++;
      if (checked === total || checked % 3 === 0 || total <= 31) {
        onProgress?.(checked, total, foundMap.size);
      }
    }
  }

  const concurrency = Math.min(8, Math.max(1, dates.length));
  await Promise.all(Array.from({ length: concurrency }, () => worker()));

  return [...foundMap.values()].sort(
    (a, b) =>
      a.isoDate.localeCompare(b.isoDate) ||
      (a.isSupplement ? 1 : 0) - (b.isSupplement ? 1 : 0) ||
      a.id - b.id
  );
}

async function getEditionPages(editionId, signal) {
  const res = await fetch(`${IOSE_BASE}/apifront/portal/edicoes/edicao_imagens/${editionId}`, { signal });
  if (!res.ok) throw new Error(`HTTP ${res.status} ao listar páginas da edição ${editionId}`);
  const data = await res.json();
  if (!data || data.erro || !Array.isArray(data.itens)) return [];
  return data.itens
    .map((i) => Number(i.pagina))
    .filter((p) => p > 0)
    .sort((a, b) => a - b);
}

function detectImageType(bytes) {
  if (bytes.length < 8) return null;
  if (bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) return "image/jpeg";
  if (bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47) return "image/png";
  return null;
}

async function downloadPageImage(editionId, pageNumber, highRes, signal) {
  const primaryUrl = `${IOSE_BASE}/apifront/portal/edicoes/imagem_diario/${editionId}/${pageNumber}${highRes ? "/zoom" : ""}`;
  const fallbackUrl = `${IOSE_BASE}/apifront/portal/edicoes/imagem_diario/${editionId}/${pageNumber}`;
  let lastErr = null;

  for (let attempt = 1; attempt <= 3; attempt++) {
    if (signal.aborted) throw new DOMException("Cancelado", "AbortError");
    const url = attempt === 3 && highRes ? fallbackUrl : primaryUrl;
    try {
      const res = await fetch(url, { signal });
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const buf = await res.arrayBuffer();
      const bytes = new Uint8Array(buf);

      if (bytes.byteLength < 2048) {
        throw new Error(`Imagem da página ${pageNumber} muito pequena (${bytes.byteLength} bytes — possível placeholder).`);
      }

      const mime = detectImageType(bytes);
      if (!mime) throw new Error(`Cabeçalho JPEG/PNG inválido na página ${pageNumber}.`);

      const blob = new Blob([bytes], { type: mime });
      const bmp = await createImageBitmap(blob);
      const width = bmp.width;
      const height = bmp.height;
      bmp.close();

      if (width < 200 || height < 200) {
        throw new Error(`Dimensões inválidas na página ${pageNumber}: ${width}x${height}px.`);
      }

      return { pageNumber, bytes, mime, width, height, url };
    } catch (err) {
      if (err.name === "AbortError") throw err;
      lastErr = err;
      if (attempt < 3) await new Promise((r) => setTimeout(r, 400 * attempt));
    }
  }
  throw new Error(`Falha ao baixar página ${pageNumber}: ${lastErr?.message || lastErr}`);
}

// --- OCR Engine (Tesseract.js in Browser) ---
async function ensureOcrWorker() {
  if (ocrWorker) return ocrWorker;
  log("Inicializando motor OCR em Português (Tesseract.js WebAssembly)...");
  ocrWorker = await window.Tesseract.createWorker("por", 1, {
    logger: (m) => {
      if (m.status === "loading language traineddata" && m.progress === 0) {
        log("Baixando modelo de idioma Português (por) para cache do navegador...");
      }
    },
  });
  log("Motor OCR Português pronto!");
  return ocrWorker;
}

async function enhanceImageForRetry(pageImg) {
  const blob = new Blob([pageImg.bytes], { type: pageImg.mime });
  const bmp = await createImageBitmap(blob);
  const scale = Math.max(bmp.width, bmp.height) < 2000 ? 1.3 : 1.0;
  const w = Math.round(bmp.width * scale);
  const h = Math.round(bmp.height * scale);

  const canvas = document.createElement("canvas");
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext("2d");
  ctx.drawImage(bmp, 0, 0, w, h);
  bmp.close();

  const imgData = ctx.getImageData(0, 0, w, h);
  const d = imgData.data;
  const contrast = 1.45;
  for (let i = 0; i < d.length; i += 4) {
    const gray = 0.299 * d[i] + 0.587 * d[i + 1] + 0.114 * d[i + 2];
    const adj = Math.max(0, Math.min(255, Math.round((gray - 128) * contrast + 128)));
    d[i] = adj;
    d[i + 1] = adj;
    d[i + 2] = adj;
  }
  ctx.putImageData(imgData, 0, 0);

  return { canvas, invScaleX: pageImg.width / w, invScaleY: pageImg.height / h };
}

async function runOcrOnPage(pageImg, enhanceForRetry) {
  const worker = await ensureOcrWorker();
  let input;
  let invScaleX = 1;
  let invScaleY = 1;

  if (enhanceForRetry) {
    const enhanced = await enhanceImageForRetry(pageImg);
    input = enhanced.canvas;
    invScaleX = enhanced.invScaleX;
    invScaleY = enhanced.invScaleY;
  } else {
    input = new Blob([pageImg.bytes], { type: pageImg.mime });
  }

  const { data } = await worker.recognize(input);
  const words = (data.words || [])
    .filter((w) => w.text && w.text.trim().length > 0 && w.bbox)
    .map((w) => ({
      text: w.text.trim(),
      x: w.bbox.x0 * invScaleX,
      y: w.bbox.y0 * invScaleY,
      width: Math.max(1, (w.bbox.x1 - w.bbox.x0) * invScaleX),
      height: Math.max(4, (w.bbox.y1 - w.bbox.y0) * invScaleY),
    }));

  return {
    pageNumber: pageImg.pageNumber,
    imageWidth: pageImg.width,
    imageHeight: pageImg.height,
    words,
    wordCount: words.length,
    fullText: data.text || "",
  };
}

// --- Searchable PDF Generator (pdf-lib) ---
function sanitizeWinAnsi(str) {
  const mapped = str
    .replace(/[\u2018\u2019]/g, "'")
    .replace(/[\u201C\u201D]/g, '"')
    .replace(/[\u2013\u2014]/g, "-")
    .replace(/\u2026/g, "...")
    .replace(/\u00A0/g, " ");
  let out = "";
  for (let i = 0; i < mapped.length; i++) {
    const code = mapped.charCodeAt(i);
    if ((code >= 0x20 && code <= 0x7e) || (code >= 0xa0 && code <= 0xff)) {
      out += mapped[i];
    }
  }
  return out;
}

async function generateSearchablePdf(edition, orderedImages, ocrByPage, signal) {
  const { PDFDocument, StandardFonts, rgb } = window.PDFLib;
  const pdfDoc = await PDFDocument.create();
  pdfDoc.setTitle(edition.displayTitle);
  pdfDoc.setAuthor("Imprensa Oficial de Sergipe (IOSE)");
  pdfDoc.setSubject(`Diário Oficial de Sergipe - ${edition.dateFormatted} (Edição ${edition.numero})`);
  pdfDoc.setCreator("Faro Diário SE Web");

  const font = await pdfDoc.embedFont(StandardFonts.Helvetica);

  for (const img of orderedImages) {
    if (signal.aborted) throw new DOMException("Cancelado", "AbortError");

    const pageWidth = TARGET_PAGE_WIDTH_PT;
    const pageHeight = pageWidth * (img.height / Math.max(1, img.width));
    const page = pdfDoc.addPage([pageWidth, pageHeight]);

    const embeddedImg =
      img.mime === "image/png"
        ? await pdfDoc.embedPng(img.bytes)
        : await pdfDoc.embedJpg(img.bytes);

    page.drawImage(embeddedImg, {
      x: 0,
      y: 0,
      width: pageWidth,
      height: pageHeight,
    });

    const ocr = ocrByPage.get(img.pageNumber);
    if (ocr && ocr.words.length > 0) {
      const scaleX = pageWidth / Math.max(1, ocr.imageWidth);
      const scaleY = pageHeight / Math.max(1, ocr.imageHeight);

      for (const word of ocr.words) {
        const clean = sanitizeWinAnsi(word.text);
        if (!clean) continue;

        const wordX = word.x * scaleX;
        const wordH = Math.max(4, word.height * scaleY);
        const fontSize = Math.max(4, Math.min(48, wordH * 0.85));
        const baselineY = Math.max(0, pageHeight - (word.y + word.height * 0.82) * scaleY);

        try {
          page.drawText(`${clean} `, {
            x: wordX,
            y: baselineY,
            size: fontSize,
            font,
            color: rgb(0, 0, 0),
            opacity: 0,
          });
        } catch {
          // Skip rare unencodable glyph
        }
      }
    }
  }

  return await pdfDoc.save();
}

// --- Independent PDF Reviewer (pdf.js) ---
function normalizeToken(text) {
  return (text || "")
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase()
    .replace(/[^a-z0-9]/g, "");
}

async function reviewPdf(pdfBytes, expectedPages, ocrByPage) {
  const errors = [];
  const pagesNeedingRedownload = new Set();
  const pagesNeedingReOcr = new Set();
  let totalExtractedWords = 0;

  if (!pdfBytes || pdfBytes.byteLength < 4096) {
    errors.push("PDF gerado está vazio ou muito pequeno.");
    return { isApproved: false, errors, pagesNeedingRedownload, pagesNeedingReOcr, totalExtractedWords };
  }

  try {
    const loadingTask = pdfjsLib.getDocument({ data: pdfBytes.slice() });
    const pdf = await loadingTask.promise;

    if (pdf.numPages !== expectedPages) {
      errors.push(`Quantidade de páginas divergente: esperado ${expectedPages}, encontrado ${pdf.numPages}.`);
    }

    const checkCount = Math.min(pdf.numPages, expectedPages);
    for (let pageNum = 1; pageNum <= checkCount; pageNum++) {
      const page = await pdf.getPage(pageNum);
      const viewport = page.getViewport({ scale: 1.0 });
      if (viewport.width < 100 || viewport.height < 100) {
        errors.push(`Página ${pageNum}: dimensões inválidas.`);
        pagesNeedingRedownload.add(pageNum);
      }

      const opList = await page.getOperatorList();
      const hasImageOp = opList.fnArray.some(
        (fn) =>
          fn === pdfjsLib.OPS.paintImageXObject ||
          fn === pdfjsLib.OPS.paintJpegXObject ||
          fn === pdfjsLib.OPS.paintInlineImageXObject
      );
      if (!hasImageOp) {
        errors.push(`Página ${pageNum}: imagem incorporada ausente no PDF.`);
        pagesNeedingRedownload.add(pageNum);
        pagesNeedingReOcr.add(pageNum);
      }

      const textContent = await page.getTextContent();
      const extractedText = textContent.items.map((it) => it.str || "").join(" ");
      const extractedWordCount = extractedText.trim().split(/\s+/).filter(Boolean).length;
      totalExtractedWords += extractedWordCount;

      const ocr = ocrByPage.get(pageNum);
      const ocrWords = ocr?.wordCount || 0;

      if (ocrWords === 0) {
        errors.push(`Página ${pageNum}: OCR não extraiu texto pesquisável.`);
        pagesNeedingReOcr.add(pageNum);
      } else if (extractedWordCount === 0) {
        errors.push(`Página ${pageNum}: camada de texto ausente no PDF gerado.`);
        pagesNeedingReOcr.add(pageNum);
      } else {
        const normPdf = normalizeToken(extractedText);
        const tokens = [...new Set(ocr.words.map((w) => normalizeToken(w.text)).filter((t) => t.length >= 3))];
        if (tokens.length > 0) {
          const found = tokens.filter((t) => normPdf.includes(t)).length;
          const ratio = found / tokens.length;
          if (ratio < 0.75) {
            errors.push(`Página ${pageNum}: cobertura de texto baixa (${Math.round(ratio * 100)}%).`);
            pagesNeedingReOcr.add(pageNum);
          }
        }
      }
    }

    await pdf.destroy();
  } catch (err) {
    errors.push(`Erro ao abrir/validar PDF gerado: ${err.message}`);
  }

  return {
    isApproved: errors.length === 0,
    errors,
    pagesNeedingRedownload,
    pagesNeedingReOcr,
    totalExtractedWords,
  };
}

// --- Full Pipeline with Review & Auto-Retry ---
async function processEdition(edition, options, signal, idx, totalEditions) {
  const baseOffset = (idx / totalEditions) * 100;
  const span = 100 / totalEditions;
  const prefix = totalEditions > 1 ? `[${idx + 1}/${totalEditions}] ` : "";
  const report = (localPct, msg) => {
    setProgress(baseOffset + (localPct / 100) * span, `${prefix}${msg}`);
    log(`${prefix}${msg}`);
  };

  report(2, `Consultando páginas da edição ${edition.numero} (ID ${edition.id})...`);
  let pageNumbers = await getEditionPages(edition.id, signal);
  if (pageNumbers.length === 0 && edition.paginas > 0) {
    pageNumbers = Array.from({ length: edition.paginas }, (_, i) => i + 1);
  }
  const expectedPages = pageNumbers.length;
  if (expectedPages === 0) throw new Error(`Não foi possível obter páginas da edição ${edition.id}.`);

  const imagesByPage = new Map();
  const ocrByPage = new Map();

  for (let i = 0; i < pageNumbers.length; i++) {
    const p = pageNumbers[i];
    const img = await downloadPageImage(edition.id, p, options.highRes, signal);
    imagesByPage.set(p, img);
    report(5 + (25 * (i + 1)) / expectedPages, `Baixando página ${p} (${i + 1}/${expectedPages}) — ${img.width}×${img.height}px...`);
  }

  for (let i = 0; i < pageNumbers.length; i++) {
    if (signal.aborted) throw new DOMException("Cancelado", "AbortError");
    const p = pageNumbers[i];
    const ocr = await runOcrOnPage(imagesByPage.get(p), false);
    ocrByPage.set(p, ocr);
    report(30 + (50 * (i + 1)) / expectedPages, `OCR (pt-BR) página ${p} (${i + 1}/${expectedPages}) — ${ocr.wordCount} palavras`);
  }

  const maxAttempts = options.maxAttempts;
  for (let attempt = 1; attempt <= maxAttempts; attempt++) {
    if (signal.aborted) throw new DOMException("Cancelado", "AbortError");

    report(84, `[Tentativa ${attempt}/${maxAttempts}] Gerando PDF pesquisável (${expectedPages} páginas)...`);
    const orderedImages = pageNumbers.map((p) => imagesByPage.get(p)).filter(Boolean);
    const pdfBytes = await generateSearchablePdf(edition, orderedImages, ocrByPage, signal);

    report(92, `[Tentativa ${attempt}/${maxAttempts}] Revisando PDF gerado (páginas, imagens e texto pesquisável)...`);
    const review = await reviewPdf(pdfBytes, expectedPages, ocrByPage);

    if (review.isApproved) {
      const sizeMb = (pdfBytes.byteLength / (1024 * 1024)).toFixed(2);
      report(
        100,
        `✔ PDF aprovado na revisão (tentativa ${attempt}/${maxAttempts}) sem erros! ${expectedPages} páginas, ${review.totalExtractedWords.toLocaleString("pt-BR")} palavras, ${sizeMb} MB.`
      );
      return { success: true, pdfBytes, sizeMb, words: review.totalExtractedWords, attempts: attempt };
    }

    log(`${prefix}[Tentativa ${attempt}/${maxAttempts}] Revisão encontrou ${review.errors.length} erro(s): ${review.errors.slice(0, 3).join(" | ")}`);
    if (attempt >= maxAttempts) {
      return { success: false, errors: review.errors, attempts: attempt };
    }

    const toRedownload = new Set(review.pagesNeedingRedownload);
    const toReOcr = new Set(review.pagesNeedingReOcr);
    for (const p of pageNumbers) {
      if (!imagesByPage.has(p)) toRedownload.add(p);
      if (!ocrByPage.has(p)) toReOcr.add(p);
    }

    for (const p of [...toRedownload].sort((a, b) => a - b)) {
      const useHiRes = attempt < 3 ? options.highRes : false;
      const img = await downloadPageImage(edition.id, p, useHiRes, signal);
      imagesByPage.set(p, img);
      toReOcr.add(p);
      log(`${prefix}Página ${p} baixada novamente (${img.width}×${img.height}px).`);
    }

    for (const p of [...toReOcr].sort((a, b) => a - b)) {
      if (signal.aborted) throw new DOMException("Cancelado", "AbortError");
      const ocr = await runOcrOnPage(imagesByPage.get(p), true);
      ocrByPage.set(p, ocr);
      log(`${prefix}OCR refeito com contraste aprimorado na página ${p} — ${ocr.wordCount} palavras.`);
    }
  }

  return { success: false, errors: ["Limite de tentativas atingido."], attempts: maxAttempts };
}

function triggerDownload(pdfBytes, filename, infoText) {
  const blob = new Blob([pdfBytes], { type: "application/pdf" });
  const url = URL.createObjectURL(blob);

  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();

  downloadsArea.classList.remove("hidden");
  const card = document.createElement("div");
  card.className = "download-card";
  card.innerHTML = `<span>✔ <strong>${filename}</strong> (${infoText})</span>`;
  const btn = document.createElement("a");
  btn.href = url;
  btn.download = filename;
  btn.textContent = "Baixar PDF";
  card.appendChild(btn);
  downloadsArea.appendChild(card);
}

// --- UI Handlers ---
function renderEditions(editions, periodLabel) {
  currentEditions = editions;
  editionsList.innerHTML = "";

  if (editions.length === 0) {
    editionsHeader.textContent = "2. Edições Encontradas no Período";
    editionsList.innerHTML = `<p class="empty-msg">Nenhuma edição publicada em ${periodLabel} (finais de semana e feriados normalmente não têm edição).</p>`;
    return;
  }

  const totalPages = editions.reduce((acc, e) => acc + (e.paginas || 0), 0);
  editionsHeader.textContent = `2. Edições Encontradas (${editions.length} edições • ${totalPages.toLocaleString("pt-BR")} páginas no total)`;

  for (const ed of editions) {
    const label = document.createElement("label");
    label.className = "edition-item";
    label.innerHTML = `
      <input type="checkbox" value="${ed.id}" checked />
      <span><span class="edition-date-tag">[${ed.dateFormatted}]</span> <strong>${ed.displayTitle}</strong> <span class="filename">→ ${ed.suggestedFileName}</span></span>
    `;
    editionsList.appendChild(label);
  }
}

async function fetchForDate(isoDate, signal) {
  const brDate = isoDate.split("-").reverse().join("/");
  dateStatus.textContent = `Consultando ${brDate}...`;
  log(`Consultando edições em ${brDate}...`);
  try {
    const found = await getEditionsByDate(isoDate, signal);
    renderEditions(found, brDate);
    if (found.length === 0) {
      dateStatus.textContent = `Nenhuma edição encontrada em ${brDate}.`;
      log(`Nenhuma edição encontrada.`);
    } else {
      const totalPages = found.reduce((acc, e) => acc + (e.paginas || 0), 0);
      dateStatus.textContent = `${found.length} edição(ões) • ${totalPages.toLocaleString("pt-BR")} páginas.`;
      found.forEach((e) => log(`  • [${e.dateFormatted}] ${e.displayTitle} (ID ${e.id})`));
    }
  } catch (err) {
    if (err.name === "AbortError") throw err;
    dateStatus.textContent = "Erro ao consultar portal IOSE.";
    log(`[ERRO] ${err.message}`);
  }
}

async function fetchForMonth(year, month, signal) {
  const label = `${String(month).padStart(2, "0")}/${year}`;
  dateStatus.textContent = `Consultando dias de ${label}...`;
  log(`Consultando todas as edições publicadas no mês ${label}...`);

  const start = new Date(year, month - 1, 1);
  const end = new Date(year, month, 0);
  const found = await getEditionsByDateRange(start, end, signal, (checked, total, count) => {
    setProgress((checked / Math.max(1, total)) * 100, `Consultando ${checked}/${total} dias (${count} edições)...`);
    dateStatus.textContent = `Consultando ${checked}/${total} dias (${count} edições)...`;
  });

  renderEditions(found, `mês ${label}`);
  const totalPages = found.reduce((acc, e) => acc + (e.paginas || 0), 0);
  dateStatus.textContent = `${found.length} edição(ões) • ${totalPages.toLocaleString("pt-BR")} páginas em ${label}.`;
  setProgress(0, "Pronto. Clique em Gerar e Revisar PDF para iniciar.");
  log(`Busca do mês ${label} concluída: ${found.length} edição(ões), ${totalPages.toLocaleString("pt-BR")} páginas.`);
}

async function fetchForYear(year, signal) {
  dateStatus.textContent = `Consultando dias do ano ${year}...`;
  log(`Consultando todas as edições publicadas no ano ${year} (pode levar alguns segundos)...`);

  const start = new Date(year, 0, 1);
  const end = new Date(year, 11, 31);
  const found = await getEditionsByDateRange(start, end, signal, (checked, total, count) => {
    setProgress((checked / Math.max(1, total)) * 100, `Consultando ${checked}/${total} dias (${count} edições)...`);
    dateStatus.textContent = `Consultando ${checked}/${total} dias (${count} edições)...`;
  });

  renderEditions(found, `ano ${year}`);
  const totalPages = found.reduce((acc, e) => acc + (e.paginas || 0), 0);
  dateStatus.textContent = `${found.length} edição(ões) • ${totalPages.toLocaleString("pt-BR")} páginas em ${year}.`;
  setProgress(0, "Pronto. Clique em Gerar e Revisar PDF para iniciar.");
  log(`Busca do ano ${year} concluída: ${found.length} edição(ões), ${totalPages.toLocaleString("pt-BR")} páginas.`);
}

async function loadLatest() {
  periodModeSelect.value = "day";
  updatePeriodModeUI();
  setBusy(true);
  try {
    const latest = await getLatestAvailableDate();
    dateInput.value = latest;
    const [yyyy, mm] = latest.split("-");
    yearInput.value = Number(yyyy);
    monthSelect.value = Number(mm);
    await fetchForDate(latest);
  } catch (err) {
    dateInput.value = new Date().toISOString().slice(0, 10);
    dateStatus.textContent = "Não foi possível consultar a última data automaticamente.";
    log(`[AVISO] ${err.message}`);
  } finally {
    setBusy(false);
  }
}

periodModeSelect.addEventListener("change", updatePeriodModeUI);

searchDateBtn.addEventListener("click", async () => {
  const mode = periodModeSelect.value;
  abortController = new AbortController();
  setBusy(true);
  try {
    if (mode === "day") {
      if (!dateInput.value) return;
      await fetchForDate(dateInput.value, abortController.signal);
    } else if (mode === "month") {
      const year = Number(yearInput.value) || new Date().getFullYear();
      const month = Number(monthSelect.value) || 1;
      await fetchForMonth(year, month, abortController.signal);
    } else {
      const year = Number(yearInput.value) || new Date().getFullYear();
      await fetchForYear(year, abortController.signal);
    }
  } catch (err) {
    if (err.name === "AbortError") {
      dateStatus.textContent = "Busca cancelada.";
      setProgress(0, "Busca cancelada pelo usuário.");
      log("[CANCELADO] Busca de edições cancelada.");
    } else {
      dateStatus.textContent = "Erro ao consultar portal IOSE.";
      log(`[ERRO] ${err.message}`);
    }
  } finally {
    abortController = null;
    setBusy(false);
  }
});

latestDateBtn.addEventListener("click", loadLatest);

selectAllBtn.addEventListener("click", () => {
  for (const cb of editionsList.querySelectorAll("input[type=checkbox]")) cb.checked = true;
});

unselectAllBtn.addEventListener("click", () => {
  for (const cb of editionsList.querySelectorAll("input[type=checkbox]")) cb.checked = false;
});

clearLogBtn.addEventListener("click", () => {
  logOutput.textContent = "";
});

cancelBtn.addEventListener("click", () => {
  abortController?.abort();
  cancelBtn.disabled = true;
  progressStatus.textContent = "Cancelando...";
});

generateBtn.addEventListener("click", async () => {
  const checkedIds = new Set(
    [...editionsList.querySelectorAll("input[type=checkbox]:checked")].map((cb) => Number(cb.value))
  );
  const selected = currentEditions.filter((e) => checkedIds.has(e.id));

  if (selected.length === 0) {
    progressStatus.textContent = "Selecione pelo menos uma edição.";
    return;
  }

  const totalPages = selected.reduce((acc, e) => acc + (e.paginas || 0), 0);
  if (selected.length >= 10 || totalPages >= 200) {
    const estMin = Math.max(10, Math.round((totalPages * 3) / 60));
    const estText = estMin >= 60
      ? `aproximadamente ${(estMin / 60).toFixed(1)} hora(s)`
      : `aproximadamente ${estMin} minutos`;
    const okToProceed = window.confirm(
      `Você selecionou ${selected.length} edições (${totalPages.toLocaleString("pt-BR")} páginas no total).\n\n` +
      `Na versão Web, isso pode levar ${estText} de processamento contínuo com esta aba aberta.\n\n` +
      `Para meses ou anos inteiros, recomendamos usar o App Desktop (muito mais rápido).\n\n` +
      `Deseja continuar mesmo assim pelo navegador?`
    );
    if (!okToProceed) return;
  }

  abortController = new AbortController();
  downloadsArea.innerHTML = "";
  downloadsArea.classList.add("hidden");
  setBusy(true);
  setProgress(1, "Iniciando...");

  const options = {
    highRes: highResCheckbox.checked,
    maxAttempts: Number(maxAttemptsSelect.value) || 5,
  };

  let ok = 0;
  let fail = 0;

  try {
    for (let i = 0; i < selected.length; i++) {
      const ed = selected[i];
      log("────────────────────────────────────────────────────────");
      log(`[${i + 1}/${selected.length}] Iniciando (${ed.dateFormatted}): ${ed.displayTitle}`);

      const res = await processEdition(ed, options, abortController.signal, i, selected.length);
      if (res.success) {
        ok++;
        triggerDownload(
          res.pdfBytes,
          ed.suggestedFileName,
          `${res.sizeMb} MB • ${res.words.toLocaleString("pt-BR")} palavras • aprovado na tentativa ${res.attempts}`
        );
      } else {
        fail++;
        log(`✖ Falha na revisão de ${ed.displayTitle}: ${(res.errors || []).join(" | ")}`);
      }
    }

    setProgress(
      100,
      fail === 0
        ? `Concluído! ${ok} PDF(s) aprovado(s) sem erros e baixado(s).`
        : `Finalizado com avisos: ${ok} aprovado(s), ${fail} com erro(s).`
    );
  } catch (err) {
    if (err.name === "AbortError") {
      progressStatus.textContent = "Operação cancelada pelo usuário.";
      log("[CANCELADO] Processo interrompido.");
    } else {
      progressStatus.textContent = `Erro: ${err.message}`;
      log(`[ERRO FATAL] ${err.message}`);
    }
  } finally {
    abortController = null;
    setBusy(false);
  }
});

// Startup
log("Faro Diário SE (Web) iniciado.");
loadLatest();
