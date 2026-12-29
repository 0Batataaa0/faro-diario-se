# Faro Diário SE

O **Faro Diário SE** é uma ferramenta gratuita para **Web, Windows, macOS e Linux** que entra automaticamente no site do **Diário Oficial do Estado de Sergipe** ([iose.se.gov.br/diario-oficial](https://iose.se.gov.br/diario-oficial)), baixa todas as páginas da data que você escolher e cria um **arquivo PDF onde você pode pesquisar qualquer palavra (`Ctrl+F` / `Cmd+F`)**.

Ele mantém **a imagem original exatamente igual ao site** (mesma estrutura, colunas, tabelas, brasões — sem tirar nem adicionar nada visualmente), colocando o texto pesquisável de forma invisível exatamente em cima de cada palavra da página. Depois de gerar o PDF, o próprio sistema **revisa todas as páginas automaticamente** e, se detectar qualquer erro, refaz o processo até o arquivo ficar aprovado sem erros.

---

## Escolha como prefere usar (Web vs. Computador)

| Forma de uso | Precisa instalar? | Velocidade (edição de 26 págs.) | Quando escolher |
| :--- | :--- | :--- | :--- |
| **[Versão Web (no navegador)](https://0Batataaa0.github.io/faro-diario-se/)** | **Não** — basta abrir o link | **~1 a 2 minutos** *(2 a 4 s/página)* | Quer praticidade imediata, usar em qualquer PC/celular ou não quer instalar nada |
| **[App Desktop (Windows / Mac / Linux)](https://github.com/0Batataaa0/faro-diario-se/releases/latest)** | Sim (baixar e extrair) | **~15 segundos no Windows** *(OCR nativo)* / ~1 min no Mac/Linux | Usa com frequência no dia a dia e quer máxima velocidade |

> **Por que a versão Web demora um pouco mais?** Porque, para ser 100% gratuita e sem servidor externo, o reconhecimento de texto (OCR) roda dentro do seu próprio navegador (em WebAssembly). Já o aplicativo para Windows usa o motor OCR nativo do próprio Windows, que é várias vezes mais rápido.

---

## Opção 1 — Usar direto pela Web (Mais fácil, sem instalar nada!)

1. Clique aqui para abrir o site: **[https://0Batataaa0.github.io/faro-diario-se/](https://0Batataaa0.github.io/faro-diario-se/)**
2. Escolha a **Data da Edição** (ou clique em **Última Disponível**).
3. Clique em **Buscar Edições** e deixe marcada a edição que deseja (Principal e/ou Suplemento).
4. Clique em **Gerar e Revisar PDF** e aguarde a barra chegar a 100%.
   *(Na primeira vez, o navegador baixa o dicionário de português uma única vez; depois fica salvo em cache.)*
5. Assim que a revisão aprovar sem erros, o PDF pesquisável será baixado automaticamente para o seu computador!

---

## Opção 2 — Baixar o Aplicativo para Computador (Windows, macOS e Linux)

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

### Como instalar e abrir em cada sistema

#### No Windows (mais simples — não precisa instalar nada extra)
1. Vá na sua pasta **Downloads** e clique com o botão direito no arquivo `faro-diario-se-...-win-x64.zip`.
2. Clique em **Extrair tudo...** → **Extrair**.
3. Abra a pasta extraída e dê **duplo clique** no arquivo **`faro-diario-se.exe`**.
4. **Se aparecer uma tela azul do Windows ("O Windows protegeu o computador"):** isso é normal em programas gratuitos sem certificado pago. Clique em **Mais informações** e depois em **Executar assim mesmo**.

> O Windows 10/11 já possui leitor de texto (OCR) em português integrado, então o programa funciona imediatamente e em altíssima velocidade!

#### No macOS (Mac)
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

#### No Linux (Ubuntu, Debian, Mint e derivados)
1. Instale o leitor de texto gratuito **Tesseract** em português abrindo o Terminal e rodando:
   ```bash
   sudo apt update && sudo apt install -y tesseract-ocr tesseract-ocr-por
   ```
2. Extraia o arquivo baixado (`tar -xzf faro-diario-se-*-linux-x64.tar.gz`).
3. Abra o programa com duplo clique em **`faro-diario-se`** (ou pelo terminal: `./faro-diario-se`).

---

## Como pesquisar no PDF gerado

Depois de abrir o PDF gerado (no Chrome, Edge, Adobe Reader, Preview do Mac ou qualquer leitor de PDF):
- No **Windows / Linux**: pressione **`Ctrl + F`**.
- No **Mac**: pressione **`Cmd + F`**.
- Digite o nome, CPF, decreto, portaria ou palavra que deseja encontrar — o leitor vai destacar o termo exatamente sobre a imagem original do Diário Oficial!

---

## Perguntas Frequentes (Ajuda)

- **"Nenhuma edição encontrada na data selecionada"**: o Diário Oficial de Sergipe normalmente não é publicado em sábados, domingos e feriados. Tente um dia útil ou clique em **Última Disponível**.
- **"O arquivo gerado altera alguma coisa do jornal oficial?"**: **Não!** Cada página do PDF contém a imagem original exata do portal IOSE; o texto pesquisável fica em uma camada 100% invisível alinhada sobre as palavras da imagem.

---

## Para usuários avançados (CLI e Código-fonte)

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
