# Faro Diário SE

O **Faro Diário SE** é um programa gratuito para **Windows, macOS e Linux** que entra automaticamente no site do **Diário Oficial do Estado de Sergipe** ([iose.se.gov.br/diario-oficial](https://iose.se.gov.br/diario-oficial)), baixa todas as páginas da data que você escolher e cria um **arquivo PDF onde você pode pesquisar qualquer palavra (`Ctrl+F` / `Cmd+F`)**.

Ele mantém **a imagem original exatamente igual ao site** (mesma estrutura, colunas, tabelas, brasões — sem tirar nem adicionar nada visualmente), colocando o texto pesquisável de forma invisível exatamente em cima de cada palavra da página. Depois de gerar o PDF, o próprio programa **revisa todas as páginas automaticamente** e, se detectar qualquer erro, refaz o processo até o arquivo ficar aprovado sem erros.

---

## Como baixar o programa (Passo a passo para iniciantes)

Você **não precisa saber mexer no GitHub** nem instalar ferramentas de programação. Siga os passos abaixo:

### Passo 1 — Acesse a página de Download (Releases)
1. Clique neste link direto: **[Baixar a versão mais recente (Releases)](https://github.com/0Batataaa0/faro-diario-se/releases/latest)**
   *(Se preferir ir pela página inicial do GitHub, basta olhar na coluna da direita, procurar a palavra **Releases** e clicar na versão mais recente.)*
2. Na página que abrir, role até a parte de baixo chamada **Assets** (se estiver fechada, clique em **Assets** para abrir a lista de arquivos).

### Passo 2 — Escolha o arquivo do seu computador
Clique no arquivo correspondente ao sistema que você usa para iniciar o download:

| Seu computador | Qual arquivo baixar em **Assets** |
| :--- | :--- |
| **Windows** (Windows 10 ou 11) | `faro-diario-se-v...-win-x64.zip` |
| **Mac mais novo** (chips Apple M1, M2, M3 ou M4) | `faro-diario-se-v...-osx-arm64.tar.gz` |
| **Mac mais antigo** (processador Intel) | `faro-diario-se-v...-osx-x64.tar.gz` |
| **Linux** (Ubuntu, Debian, Fedora, etc.) | `faro-diario-se-v...-linux-x64.tar.gz` |

> **Não sabe se seu Mac é Apple Silicon ou Intel?** Clique no ícone da maçã (``) no canto superior esquerdo da tela → **Sobre Este Mac**. Se aparecer **Chip: Apple M1/M2/M3/M4**, baixe `osx-arm64`. Se aparecer **Processador: Intel**, baixe `osx-x64`.

---

## Como instalar e abrir em cada sistema

### No Windows (mais simples — não precisa instalar nada extra)
1. Vá na sua pasta **Downloads** e clique com o botão direito no arquivo `faro-diario-se-...-win-x64.zip`.
2. Clique em **Extrair tudo...** → **Extrair**.
3. Abra a pasta extraída e dê **duplo clique** no arquivo **`faro-diario-se.exe`**.
4. **Se aparecer uma tela azul do Windows ("O Windows protegeu o computador"):** isso é normal em programas gratuitos sem certificado pago. Clique em **Mais informações** e depois em **Executar assim mesmo**.

> O Windows 10/11 já possui leitor de texto (OCR) em português integrado, então o programa funciona imediatamente!

---

### No macOS (Mac)
O Mac precisa do leitor de texto gratuito **Tesseract** (instalação única, leva 1 minuto):
1. Abra o aplicativo **Terminal** (pressione `Cmd + Espaço`, digite `Terminal` e aperte Enter).
2. Se você ainda não tem o Homebrew, cole o comando abaixo no Terminal e aperte Enter:
   ```bash
   /bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
   ```
3. Depois, instale o Tesseract em português colando este comando e apertando Enter:
   ```bash
   brew install tesseract tesseract-lang
   ```
4. Agora vá na pasta **Downloads**, dê duplo clique no arquivo `faro-diario-se-...-osx-....tar.gz` para extrair.
5. Abra a pasta extraída e dê duplo clique em **`faro-diario-se`**.
   - **Se o macOS bloquear por "desenvolvedor não verificado":** clique com o botão direito em `faro-diario-se` → **Abrir** → **Abrir** (ou vá em *Ajustes do Sistema → Privacidade e Segurança* e clique em **Abrir Mesmo Assim**).

---

### No Linux (Ubuntu, Debian, Mint e derivados)
1. Instale o leitor de texto gratuito **Tesseract** em português abrindo o Terminal e rodando:
   ```bash
   sudo apt update && sudo apt install -y tesseract-ocr tesseract-ocr-por
   ```
2. Extraia o arquivo baixado (`tar -xzf faro-diario-se-*-linux-x64.tar.gz`).
3. Abra o programa com duplo clique em **`faro-diario-se`** (ou pelo terminal: `./faro-diario-se`).

---

## Como usar o programa (Passo a passo)

1. **Abra o Faro Diário SE**: ao abrir, ele já busca automaticamente a **última data publicada** no Diário Oficial de Sergipe.
2. **Escolha a data desejada**: clique no calendário em **Data da Edição**, escolha o dia e clique em **Buscar Edições**.
   - Se naquele dia houver edição principal e **Suplemento**, ambas aparecerão na lista com caixinhas marcadas (você pode desmarcar a que não quiser).
3. **Escolha onde salvar (opcional)**: por padrão os PDFs são salvos na sua pasta `Documentos/FaroDiarioSE`. Se quiser mudar, clique em **Escolher Pasta...**.
4. **Clique em "Gerar e Revisar PDF"**:
   - O programa vai baixar todas as páginas em alta resolução;
   - Vai ler todo o texto em português com OCR mantendo o layout exato das imagens;
   - Vai montar o PDF pesquisável;
   - Vai **revisar o PDF pronto** (conferindo número de páginas, imagens e texto pesquisável) e **refazer automaticamente** se detectar qualquer falha!
5. **Abra e pesquise no PDF**: quando terminar, clique em **Abrir PDF**. Dentro do leitor de PDF (Chrome, Edge, Adobe Reader, Preview, etc.), pressione **`Ctrl + F`** (Windows/Linux) ou **`Cmd + F`** (Mac) e digite qualquer nome, CPF, portaria ou palavra que deseja encontrar!

---

## Perguntas Frequentes (Ajuda)

- **"Nenhuma edição encontrada na data selecionada"**: o Diário Oficial de Sergipe normalmente não é publicado em sábados, domingos e feriados. Tente um dia útil ou clique no botão **Última Disponível**.
- **"O programa demora muito?"**: no Windows, uma edição de 8 a 26 páginas costuma levar cerca de **10 a 30 segundos**. No macOS/Linux (via Tesseract), pode levar cerca de 1 a 2 minutos dependendo do tamanho da edição.
- **"O arquivo gerado altera alguma coisa do jornal oficial?"**: **Não!** Cada página do PDF contém a imagem original exata do portal IOSE; o texto pesquisável fica em uma camada 100% invisível alinhada sobre as palavras da imagem.

---

## Para usuários avançados (Linha de comando e Código-fonte)

Cada pacote da Release também inclui a ferramenta de linha de comando `faro-diario-se-cli`:

```bash
# Gerar e revisar a última edição publicada
./faro-diario-se-cli --latest

# Escolher uma data específica e pasta de destino
./faro-diario-se-cli --date 2026-12-28 --out ./pdfs --max-attempts 5
```

### Compilar a partir do código-fonte (.NET 8 SDK)
```bash
git clone https://github.com/0Batataaa0/faro-diario-se.git
cd faro-diario-se
dotnet build FaroDiarioSE.sln -c Release
dotnet run --project src/FaroDiarioSE.Desktop/FaroDiarioSE.Desktop.csproj
```

## Licença
Distribuído sob a licença **MIT** ([LICENSE](LICENSE)).
